using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace Actions;

internal sealed record ScenarioSuite(int DefaultReadVolume = 40, ScenarioCase[]? Scenarios = null,
    string[]? InstalledApps = null);

internal sealed record ScenarioCase(
    string Input,
    string? Expect,
    int? Percent = null,
    int? DeltaStep = null,
    int? TargetPercent = null,
    int? ReadVolume = null,
    string? UiLang = null,
    string? ExpectTitle = null,
    bool RequireMl = false);

/// <summary>Runs tests/scenarios.json through search and the model without a window.</summary>
/// <remarks>
/// Repeats the search stages of Palette.Refresh. Change both together.
/// </remarks>
internal static class ScenarioChecks
{
    static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    static string? FindScenariosPath()
    {
        var root = AppPaths.ProjectRoot();
        if (root != null)
        {
            var inProject = Path.Combine(root, "tests", "scenarios.json");
            if (File.Exists(inProject)) return inProject;
        }
        var nextToExe = Path.Combine(AppContext.BaseDirectory, "tests", "scenarios.json");
        return File.Exists(nextToExe) ? nextToExe : null;
    }

    static string ResolveScenariosPath(string file)
    {
        if (Path.IsPathRooted(file)) return file;
        var full = Path.GetFullPath(file);
        if (File.Exists(full)) return full;
        var root = AppPaths.ProjectRoot();
        return root != null ? Path.Combine(root, file) : full;
    }

    public static int Run(string directory, string? scenariosFile = null)
    {
        Directory.CreateDirectory(directory);
        string? path = scenariosFile != null ? ResolveScenariosPath(scenariosFile) : FindScenariosPath();
        string stem = path != null ? Path.GetFileNameWithoutExtension(path) : "scenarios";
        if (string.IsNullOrWhiteSpace(stem)) stem = "scenarios";
        string logPath = Path.Combine(directory, stem + ".txt");
        try
        {
            if (path == null || !File.Exists(path))
            {
                File.WriteAllText(logPath, $"FAIL: {scenariosFile ?? "tests/scenarios.json"} not found");
                return 1;
            }

            var suite = JsonSerializer.Deserialize<ScenarioSuite>(File.ReadAllText(path), JsonOptions);
            var cases = suite?.Scenarios ?? [];
            if (cases.Length == 0)
            {
                File.WriteAllText(logPath, $"FAIL: no scenarios in {Path.GetFileName(path)}");
                return 1;
            }

            int defaultReadVolume = suite!.DefaultReadVolume;
            UsageHistory.ClearInMemoryForTest();
            Localization.Reload();
            if (suite.InstalledApps != null) AppIndex.SetForTest(suite.InstalledApps);
            else if (cases.Any(c => c.Expect == nameof(Command.LaunchApp))) StartMenu.Refresh();

            int pass = 0, partial = 0, fail = 0;
            int nLex = 0, nMl = 0, nHyb = 0, nNone = 0;
            int modelTopGains = 0, modelTopLosses = 0;
            var issues = new List<string>();
            var sw = Stopwatch.StartNew();

            using var model = new LocalModel();
            // Warm up once so the first ML scenario exercises the loaded worker consistently.
            model.Predict("", CancellationToken.None).GetAwaiter().GetResult();

            for (int i = 0; i < cases.Length; i++)
            {
                var sc = cases[i];
                Localization.SetLanguage(sc.UiLang ?? "en", persist: false);
                int readVolume = sc.ReadVolume ?? defaultReadVolume;

                // Execute the same non-UI stages as Palette.Refresh -> SuggestAsync -> RenderRows.
                var lexical = Search.FindScored(sc.Input);
                bool usedModel = Search.NeedsModel(sc.Input, lexical);
                ModelPrediction[] ml = [];
                SearchHit[] finalHits = lexical;
                if (usedModel)
                {
                    ml = model.Predict(sc.Input, CancellationToken.None).GetAwaiter().GetResult();
                    if (ml.Length > 0)
                    {
                        var merged = Search.Merge(lexical, ml);
                        if (merged.Length > 0)
                            finalHits = merged;
                    }
                }

                string stage;
                if (usedModel && lexical.Length > 0) { stage = "hyb"; nHyb++; }
                else if (usedModel) { stage = "ml"; nMl++; }
                else if (lexical.Length > 0) { stage = "lex"; nLex++; }
                else { stage = "none"; nNone++; }

                // Resolve relative target volume with the exact same helper used by Palette.RenderRows.
                var resolved = finalHits.Select(h =>
                {
                    var item = h.Item;
                    int? target = item.IsRelativePercent
                        ? item.Percent ?? item.ResolveRelativePercent(readVolume)
                        : item.Percent;
                    return (Hit: h, Target: target);
                }).ToArray();

                // Count changes to the first command separately from worker invocations.
                bool CorrectTop(SearchHit[] hits) => sc.Expect == null ? hits.Length == 0 :
                    hits.Length > 0 && string.Equals(hits[0].Item.Id.ToString(), sc.Expect, StringComparison.OrdinalIgnoreCase)
                    && (sc.ExpectTitle == null || hits[0].Item.Title == sc.ExpectTitle);
                if (usedModel && CorrectTop(lexical) != CorrectTop(finalHits))
                {
                    if (CorrectTop(finalHits)) modelTopGains++;
                    else modelTopLosses++;
                }

                if (sc.Expect == null)
                {
                    if (resolved.Length == 0)
                    {
                        pass++;
                    }
                    else
                    {
                        fail++;
                        issues.Add($"FAIL #{i + 1} \"{sc.Input}\" [{stage}] exp=empty got={FormatHits(resolved)}");
                    }
                    continue;
                }

                if (!Enum.TryParse<Command>(sc.Expect, ignoreCase: true, out var expectedId))
                {
                    fail++;
                    issues.Add($"FAIL #{i + 1} \"{sc.Input}\" [{stage}] invalid expect={sc.Expect}");
                    continue;
                }

                int rankIdx = Array.FindIndex(resolved, r => r.Hit.Item.Id == expectedId);
                if (rankIdx < 0)
                {
                    fail++;
                    issues.Add($"FAIL #{i + 1} \"{sc.Input}\" [{stage}] exp={expectedId} got={FormatHits(resolved)}");
                    continue;
                }

                var matched = resolved[rankIdx];
                var warns = new List<string>();
                if (rankIdx > 0)
                    warns.Add($"rank={rankIdx + 1}");
                if (sc.Percent != null && matched.Hit.Item.Percent != sc.Percent)
                    warns.Add($"p:{Fmt(matched.Hit.Item.Percent)}!={sc.Percent}");
                if (sc.DeltaStep != null && matched.Hit.Item.DeltaStep != sc.DeltaStep)
                    warns.Add($"d:{Fmt(matched.Hit.Item.DeltaStep)}!={sc.DeltaStep}");
                if (sc.TargetPercent != null && matched.Target != sc.TargetPercent)
                    warns.Add($"t:{Fmt(matched.Target)}!={sc.TargetPercent}");
                if (sc.ExpectTitle != null && matched.Hit.Item.Title != sc.ExpectTitle)
                    warns.Add($"title:{matched.Hit.Item.Title}!={sc.ExpectTitle}");
                if (sc.RequireMl && !ml.Any(p => Search.FromModel(p.Command, p.Percent)?.Id == expectedId))
                    warns.Add("no-ml");

                if (warns.Count == 0)
                {
                    pass++;
                }
                else
                {
                    partial++;
                    issues.Add($"PARTIAL #{i + 1} \"{sc.Input}\" [{stage}] warn:{string.Join(",", warns)} | got={FormatHits(resolved)}");
                }
            }

            sw.Stop();
            var sb = new StringBuilder();
            sb.Append($"SCENARIOS: {cases.Length} | PASS: {pass} | PARTIAL: {partial} | FAIL: {fail} | lex={nLex} ml={nMl} hyb={nHyb} none={nNone} | {sw.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture)}s");
            sb.Append($" | model top-1 gains={modelTopGains} losses={modelTopLosses}");
            foreach (var line in issues)
                sb.AppendLine().Append(line);
            File.WriteAllText(logPath, sb.ToString());
            return fail > 0 ? 1 : 0;
        }
        catch (Exception ex)
        {
            File.WriteAllText(logPath, "FAIL: " + ex.Message);
            return 1;
        }
        finally
        {
            Localization.SetLanguage("en", persist: false);
        }
    }

    static string Fmt(int? v) => v?.ToString(CultureInfo.InvariantCulture) ?? "null";

    static string FormatHits((SearchHit Hit, int? Target)[] hits)
    {
        if (hits.Length == 0) return "empty";
        return string.Join(",", hits.Select(h =>
        {
            var item = h.Hit.Item;
            var meta = new List<string>(3);
            if (item.Percent != null) meta.Add($"p={item.Percent}");
            if (item.DeltaStep != null) meta.Add($"d={item.DeltaStep}");
            if (item.IsRelativePercent && h.Target != null) meta.Add($"t={h.Target}");
            meta.Add(h.Hit.Score.ToString("0.00", CultureInfo.InvariantCulture));
            return $"{item.Id}({string.Join(",", meta)})";
        }));
    }
}
