using System;
using System.IO;
using System.Linq;

namespace Actions;

/// <summary>A file that search can offer. Seconds is the last use if Used is set, otherwise the last change.</summary>
internal sealed record IndexedFile(string FilePath, long Seconds, bool Used = false)
{
    public string Name { get; } = Path.GetFileName(FilePath);
    public string NormalizedStem { get; } = Path.GetFileNameWithoutExtension(FilePath).ToLowerInvariant().Replace('ё', 'е');
    public string Extension { get; } = Path.GetExtension(FilePath).TrimStart('.').ToLowerInvariant();

    /// <summary>When and where: today's time or a date, then the folder name.</summary>
    public string Meta => Describe(FilePath, Seconds);

    public static string Describe(string path, long seconds)
    {
        string? folder = Path.GetFileName(Path.GetDirectoryName(path));
        if (string.IsNullOrWhiteSpace(folder) || folder.StartsWith('.')) folder = null;
        string? stamp = null;
        if (seconds is > 0 and <= 253402300799)
        {
            var local = DateTimeOffset.FromUnixTimeSeconds(seconds).LocalDateTime;
            stamp = local.ToString(local.Date == DateTime.Today ? "HH:mm" : local.Year == DateTime.Today.Year ? "dd.MM" : "dd.MM.yyyy");
        }
        if (stamp != null && folder != null) return $"{stamp} · {folder}";
        return stamp ?? folder ?? Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
    }
}

/// <summary>Files that search and Recent can offer, newest first. RecentFiles fills it on Windows.</summary>
/// <remarks>
/// Names stay in memory on this device. They never reach the model or a web search.
/// </remarks>
internal static class FileIndex
{
    static volatile IndexedFile[] files = [];

    public static IndexedFile[] All => files;

    public static void Set(IndexedFile[] found) => files = found;

    internal static void SetForTest(params string[] paths) =>
        files = paths.Select((path, i) => new IndexedFile(path, 1_700_000_000 - i)).ToArray();
}
