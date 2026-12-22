using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Actions;

internal sealed record UsageEntry(int Count, long LastUtcSeconds, long Sequence = 0);

/// <summary>Ranks home suggestions by use, keeps pins and recalls recent queries.</summary>
/// <remarks>
/// Checks must call ClearInMemoryForTest first. Otherwise they write to the user's real history.
/// </remarks>
internal static class UsageHistory
{
    static readonly Dictionary<string, UsageEntry> stats = new(StringComparer.OrdinalIgnoreCase);
    static readonly List<string> recentQueries = [];
    static bool loaded;
    static readonly List<Command> pins = [];
    static bool inMemory;
    public static int PinCount => pins.Count;
    public static bool IsPinned(Command id) => pins.Contains(id);
    public static bool CanPin(Suggestion item) => ActionCatalog.All.Contains(item.Spec)
        && item.Percent == null && item.Delta == null && item.Payload == null;

    public static bool TogglePin(Command id)
    {
        EnsureLoaded();
        if (!pins.Remove(id))
        {
            if (pins.Count >= 3 || !ActionCatalog.All.Any(a => a.Id == id)) return false;
            pins.Add(id);
        }
        if (!inMemory) UserSettings.SavePins(string.Join(',', pins));
        return true;
    }

    public static IReadOnlyList<string> RecentQueries => recentQueries;

    public static void EnsureLoaded()
    {
        if (loaded) return;
        loaded = true;
        pins.AddRange(ParsePins(UserSettings.LoadPins()));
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

    /// <summary>Settings return values in lower case, so names must match without case.</summary>
    internal static Command[] ParsePins(string saved) =>
        saved.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(name => Enum.TryParse<Command>(name, ignoreCase: true, out var id) ? id : (Command?)null)
            .Where(id => ActionCatalog.All.Any(a => a.Id == id)).Select(id => id!.Value)
            .Distinct().Take(3).ToArray();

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
        // Existing histories have second precision. Break ties even for rapid repeats.
        long sequence = stats.Values.Select(entry => entry.Sequence).DefaultIfEmpty().Max() + 1;
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        stats[key] = new UsageEntry((stats.GetValueOrDefault(key)?.Count ?? 0) + 1, now, sequence);
        Save();
    }

    public static Suggestion[] RecentCommands()
    {
        EnsureLoaded();
        return ActionCatalog.All.Where(spec => !IsPinned(spec.Id) && stats.ContainsKey(spec.Id.ToString()))
            .Select(spec => (spec, usage: stats[spec.Id.ToString()]))
            .Where(item => item.usage.Count > 0 && item.usage.LastUtcSeconds is > 0 and <= 253402300799)
            .OrderByDescending(item => item.usage.LastUtcSeconds).ThenByDescending(item => item.usage.Sequence)
            .Take(3).Select(item =>
            {
                var time = DateTimeOffset.FromUnixTimeSeconds(item.usage.LastUtcSeconds).LocalDateTime;
                return item.spec.ToSuggestion(subtitle: time.ToString(time.Date == DateTime.Today ? "HH:mm" : "dd.MM.yyyy  HH:mm"));
            }).ToArray();
    }

    /// <summary>
    /// Returns up to 3 home suggestions ranked by frecency, filled with default Home items on first run.
    /// </summary>
    public static Suggestion[] GetHomeSuggestions()
    {
        EnsureLoaded();
        if (stats.Count == 0 && pins.Count == 0) return ActionCatalog.Home;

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

        return pins.Select(id => ActionCatalog.All.First(a => a.Id == id))
            .Concat(ranked.Where(spec => !IsPinned(spec.Id)))
            .Take(3).Select(s => s.ToSuggestion()).ToArray();
    }

    /// <summary>
    /// Clears in-memory history without touching disk (used by automated Checks for deterministic tests).
    /// </summary>
    internal static void ClearInMemoryForTest()
    {
        inMemory = true;
        pins.Clear();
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
        if (inMemory) return;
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
