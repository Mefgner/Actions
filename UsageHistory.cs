using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Actions;

internal sealed record UsageEntry(int Count, long LastUtcSeconds);

/// <summary>
/// Tracks command frecency (frequency + recency) and recent query history in %LocalAppData%\Actions\history.json.
/// </summary>
internal static class UsageHistory
{
    static readonly Dictionary<string, UsageEntry> stats = new(StringComparer.OrdinalIgnoreCase);
    static readonly List<string> recentQueries = [];
    static bool loaded;

    public static IReadOnlyList<string> RecentQueries => recentQueries;

    public static void EnsureLoaded()
    {
        if (loaded) return;
        loaded = true;
        try
        {
            var path = HistoryPath();
            if (path == null || !File.Exists(path)) return;
            var data = JsonSerializer.Deserialize<Dictionary<string, UsageEntry>>(File.ReadAllText(path));
            if (data == null) return;
            foreach (var (k, v) in data) stats[k] = v;
        }
        catch { }
    }

    public static void Record(Suggestion item, string query)
    {
        var trimmed = query.Trim();
        if (trimmed.Length > 0)
        {
            recentQueries.RemoveAll(q => q.Equals(trimmed, StringComparison.OrdinalIgnoreCase));
            recentQueries.Insert(0, trimmed);
            if (recentQueries.Count > 20) recentQueries.RemoveAt(recentQueries.Count - 1);
        }

        // Only track built-in catalog actions for the Home top-3 list.
        if (!ActionCatalog.All.Any(a => a.Id == item.Id)) return;

        EnsureLoaded();
        string key = item.Id.ToString();
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        stats[key] = stats.TryGetValue(key, out var prev)
            ? new UsageEntry(prev.Count + 1, now)
            : new UsageEntry(1, now);
        Save();
    }

    /// <summary>
    /// Returns up to 3 home suggestions ranked by frecency, filled with default Home items on first run.
    /// </summary>
    public static Suggestion[] GetHomeSuggestions()
    {
        EnsureLoaded();
        if (stats.Count == 0) return ActionCatalog.Home;

        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var ranked = stats
            .Select(kv =>
            {
                if (!Enum.TryParse<Command>(kv.Key, out var id)) return (Spec: (ActionSpec?)null, Score: 0.0);
                var spec = ActionCatalog.All.FirstOrDefault(a => a.Id == id);
                if (spec == null) return (Spec: (ActionSpec?)null, Score: 0.0);
                double ageHours = Math.Max(0, (now - kv.Value.LastUtcSeconds) / 3600.0);
                double recencyBoost = 1.0 / (1.0 + ageHours / 24.0);
                return (Spec: (ActionSpec?)spec, Score: kv.Value.Count * (0.5 + recencyBoost));
            })
            .Where(x => x.Spec != null)
            .OrderByDescending(x => x.Score)
            .Select(x => x.Spec!)
            .ToList();

        foreach (var def in ActionCatalog.All.Where(a => a.ShowOnHome))
        {
            if (ranked.Count >= 3) break;
            if (!ranked.Contains(def)) ranked.Add(def);
        }

        return ranked.Take(3).Select(s => s.ToSuggestion()).ToArray();
    }

    /// <summary>
    /// Clears in-memory history without touching disk (used by automated Checks for deterministic tests).
    /// </summary>
    internal static void ClearInMemoryForTest()
    {
        loaded = true;
        stats.Clear();
        recentQueries.Clear();
    }

    static string? HistoryPath()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return string.IsNullOrWhiteSpace(appData) ? null : Path.Combine(appData, "Actions", "history.json");
    }

    static void Save()
    {
        try
        {
            var path = HistoryPath();
            if (path == null) return;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(stats));
        }
        catch { }
    }
}
