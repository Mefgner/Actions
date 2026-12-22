using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Actions;

internal sealed record UsageEntry(int Count, long LastUtcSeconds, long Sequence = 0);

/// <summary>Fills Recent, Frequent and Pinned with commands, programs and files, and recalls recent queries.</summary>
/// <remarks>
/// Keys in history.json and pins.json: a command name, "app:" with a shortcut path, or "file:" with a file path.
/// Checks must call ClearInMemoryForTest first. Otherwise they write to the user's real history.
/// </remarks>
internal static class UsageHistory
{
    internal const int HomeRows = 5;
    const int MaxPins = 30;
    const int MaxEntries = 300;
    const string AppKey = "app:", FileKey = "file:";

    static readonly Dictionary<string, UsageEntry> stats = new(StringComparer.OrdinalIgnoreCase);
    static readonly List<string> pins = [];
    static readonly List<string> recentQueries = [];
    static bool loaded;
    static bool inMemory;

    public static IReadOnlyList<string> RecentQueries => recentQueries;

    /// <summary>What history remembers about an item, or null for results such as a sum or a web search.</summary>
    internal static string? Key(Suggestion item) => item.Id switch
    {
        Command.LaunchApp when item.Payload != null => AppKey + item.Payload,
        Command.File or Command.CopyFile or Command.OpenFile or Command.RevealFile when item.Payload != null => FileKey + item.Payload,
        _ => ActionCatalog.All.Any(spec => spec.Id == item.Id) ? item.Id.ToString() : null
    };

    // A removed file or program keeps its entry but is not offered.
    static Suggestion? Resolve(string key)
    {
        if (key.StartsWith(FileKey, StringComparison.OrdinalIgnoreCase))
        {
            string path = key[FileKey.Length..];
            if (!File.Exists(path)) return null;
            var file = FileIndex.All.FirstOrDefault(f => f.FilePath.Equals(path, StringComparison.OrdinalIgnoreCase))
                ?? new IndexedFile(path, 0);
            return ToSuggestion(file);
        }
        if (key.StartsWith(AppKey, StringComparison.OrdinalIgnoreCase))
        {
            string path = key[AppKey.Length..];
            var app = AppIndex.All.FirstOrDefault(a => a.ShortcutPath.Equals(path, StringComparison.OrdinalIgnoreCase));
            return app == null ? null : ActionCatalog.LaunchAppSpec.ToSuggestion(titleOverride: app.Name, payload: app.ShortcutPath);
        }
        return Enum.TryParse<Command>(key, ignoreCase: true, out var id)
            ? ActionCatalog.All.FirstOrDefault(spec => spec.Id == id)?.ToSuggestion() : null;
    }

    internal static Suggestion ToSuggestion(IndexedFile file) =>
        ActionCatalog.FileSpec.ToSuggestion(titleOverride: file.Name, subtitle: file.Meta, payload: file.FilePath);

    public static bool CanPin(Suggestion item) => Key(item) != null;

    public static bool IsPinned(Suggestion item)
    {
        EnsureLoaded();
        return Key(item) is { } key && pins.Contains(key, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Pins or unpins an item. A new pin goes last. Returns false when the list is full.</summary>
    public static bool TogglePin(Suggestion item)
    {
        EnsureLoaded();
        if (Key(item) is not { } key) return false;
        if (pins.RemoveAll(pin => pin.Equals(key, StringComparison.OrdinalIgnoreCase)) == 0)
        {
            if (pins.Count >= MaxPins) return false;
            pins.Add(key);
        }
        Save("pins.json", pins);
        return true;
    }

    public static void EnsureLoaded()
    {
        if (loaded) return;
        loaded = true;
        foreach (var (key, entry) in Load<Dictionary<string, UsageEntry>>("history.json") ?? [])
            if (entry != null) stats[key] = entry;
        // Versions up to 0.3.0 kept up to three pinned commands in the settings.
        pins.AddRange(Load<List<string>>("pins.json") ?? ParsePins(UserSettings.LoadPins()).Select(id => id.ToString()).ToList());
    }

    /// <summary>Settings return values in lower case, so names must match without case.</summary>
    internal static Command[] ParsePins(string saved) =>
        saved.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(name => Enum.TryParse<Command>(name, ignoreCase: true, out var id) ? id : (Command?)null)
            .Where(id => ActionCatalog.All.Any(a => a.Id == id)).Select(id => id!.Value)
            .Distinct().ToArray();

    public static void Record(Suggestion item, string query)
    {
        var trimmed = query.Trim();
        if (trimmed.Length > 0)
        {
            recentQueries.RemoveAll(q => q.Equals(trimmed, StringComparison.OrdinalIgnoreCase));
            recentQueries.Insert(0, trimmed);
            if (recentQueries.Count > 20) recentQueries.RemoveAt(recentQueries.Count - 1);
        }

        if (Key(item) is not { } key) return;
        EnsureLoaded();
        // Existing histories have second precision. Break ties even for rapid repeats.
        long sequence = stats.Values.Select(entry => entry.Sequence).DefaultIfEmpty().Max() + 1;
        stats[key] = new UsageEntry((stats.GetValueOrDefault(key)?.Count ?? 0) + 1, Now(), sequence);
        foreach (var old in stats.OrderByDescending(entry => entry.Value.LastUtcSeconds).Skip(MaxEntries).ToArray())
            stats.Remove(old.Key);
        Save("history.json", stats);
    }

    static long Now() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    /// <summary>
    /// The last used commands, programs and files. Includes files used in other programs when Windows lists them,
    /// otherwise the newest files.
    /// </summary>
    public static Suggestion[] Recent()
    {
        EnsureLoaded();
        bool listed = FileIndex.All.Any(file => file.Used);
        return stats.Where(entry => entry.Value.LastUtcSeconds is > 0 and <= 253402300799)
            .Select(entry => (entry.Key, entry.Value.LastUtcSeconds, entry.Value.Sequence))
            .Concat(FileIndex.All.Where(file => file.Used == listed).Take(HomeRows)
                .Select(file => (Key: FileKey + file.FilePath, LastUtcSeconds: file.Seconds, Sequence: 0L)))
            .OrderByDescending(entry => entry.LastUtcSeconds).ThenByDescending(entry => entry.Sequence)
            .DistinctBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase)
            .Select(entry => Resolve(entry.Key)).OfType<Suggestion>()
            .Take(HomeRows).ToArray();
    }

    /// <summary>Ranks by how often and how recently something was used here. Default commands fill the free rows.</summary>
    public static Suggestion[] Frequent()
    {
        EnsureLoaded();
        long now = Now();
        return stats.OrderByDescending(entry =>
            {
                double age = Math.Max(0, (now - entry.Value.LastUtcSeconds) / 3600.0);
                return entry.Value.Count * (0.5 + 1.0 / (1.0 + age / 24.0));
            })
            .Select(entry => entry.Key)
            .Concat(ActionCatalog.All.OrderByDescending(spec => spec.ShowOnHome).Select(spec => spec.Id.ToString()))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(Resolve).OfType<Suggestion>()
            .Take(HomeRows).ToArray();
    }

    public static Suggestion[] Pinned()
    {
        EnsureLoaded();
        return pins.Select(Resolve).OfType<Suggestion>().ToArray();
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

    static string? PathOf(string name)
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return string.IsNullOrWhiteSpace(appData) ? null : Path.Combine(appData, "Actions", name);
    }

    static T? Load<T>(string name) where T : class
    {
        try
        {
            var path = PathOf(name);
            return path == null || !File.Exists(path) ? null : JsonSerializer.Deserialize<T>(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    static void Save<T>(string name, T value)
    {
        if (inMemory) return;
        try
        {
            var path = PathOf(name);
            if (path == null) return;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(value));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
