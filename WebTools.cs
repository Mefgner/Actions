using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Actions;

internal sealed record SearchEngineSpec(string Id, string Name, string UrlTemplate, string[] Prefixes)
{
    public string BuildUrl(string query) => string.Format(UrlTemplate, Uri.EscapeDataString(query));
}

/// <summary>
/// Configurable web search engines, direct URL detection, and local filesystem path detection.
/// </summary>
internal static class WebTools
{
    public const string DefaultEngineId = "google";

    public static readonly SearchEngineSpec[] Engines =
    [
        new("google", "Google", "https://www.google.com/search?q={0}", ["g", "google"]),
        new("duckduckgo", "DuckDuckGo", "https://duckduckgo.com/?q={0}", ["ddg", "duck"]),
        new("bing", "Bing", "https://www.bing.com/search?q={0}", ["bing"]),
        new("perplexity", "Perplexity", "https://www.perplexity.ai/search?q={0}", ["px", "perplexity"]),
        new("youtube", "YouTube", "https://www.youtube.com/results?search_query={0}", ["yt", "youtube"]),
        new("wikipedia", "Wikipedia", "https://en.wikipedia.org/wiki/Special:Search?search={0}", ["wiki", "w"])
    ];

    static readonly Regex ExplicitScheme = new(
        @"^https?://\S+$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    static readonly Regex LocalhostUrl = new(
        @"^(?:localhost|127\.0\.0\.1)(?::\d{1,5})?(?:/\S*)?$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    static readonly Regex BareDomain = new(
        @"^(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+(?:com|org|net|io|dev|ai|app|gg|me|co|ru|ua|uk|de|fr|pl|eu|gov|edu|tv|info|xyz|tech|cloud)(?::\d{1,5})?(?:/\S*)?$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static SearchEngineSpec ActiveEngine => FindEngine(Localization.LoadSearchEngine());

    public static SearchEngineSpec FindEngine(string? id) =>
        Engines.FirstOrDefault(e => e.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) ?? Engines[0];

    /// <summary>
    /// Detects explicit URLs (https://...), localhost:PORT, or valid bare domains (github.com/user).
    /// </summary>
    public static string? TryParseUrl(string rawInput)
    {
        var input = rawInput.Trim();
        if (input.Length < 4 || input.Contains(' ')) return null;
        if (ExplicitScheme.IsMatch(input)) return input;
        if (LocalhostUrl.IsMatch(input)) return "http://" + input;
        if (BareDomain.IsMatch(input)) return "https://" + input;
        return null;
    }

    /// <summary>
    /// Detects existing local paths (C:\..., %AppData%, ~\Desktop).
    /// </summary>
    public static string? TryParseExistingPath(string rawInput)
    {
        var input = rawInput.Trim().Trim('"');
        if (input.Length < 2) return null;
        bool looksLikePath = input.StartsWith("~\\", StringComparison.Ordinal) || input.StartsWith("~/", StringComparison.Ordinal)
            || input.Contains('%') || (input.Length >= 3 && char.IsLetter(input[0]) && input[1] == ':' && (input[2] == '\\' || input[2] == '/'));
        if (!looksLikePath) return null;

        try
        {
            string expanded = Environment.ExpandEnvironmentVariables(input);
            if (expanded.StartsWith("~\\", StringComparison.Ordinal) || expanded.StartsWith("~/", StringComparison.Ordinal))
                expanded = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), expanded[2..]);
            if (Directory.Exists(expanded) || File.Exists(expanded))
                return Path.GetFullPath(expanded);
        }
        catch { }
        return null;
    }

    /// <summary>
    /// Matches explicit web search prefixes: "? query", "g query", "yt query", "wiki query", etc.
    /// </summary>
    public static (SearchEngineSpec Engine, string Query)? TryParseExplicitSearch(string rawInput)
    {
        var input = rawInput.Trim();
        if (input.Length < 3) return null;

        if (input.StartsWith("? ", StringComparison.Ordinal))
        {
            var q = input[2..].Trim();
            return q.Length > 0 ? (ActiveEngine, q) : null;
        }

        int space = input.IndexOf(' ');
        if (space <= 0) return null;
        string prefix = input[..space].ToLowerInvariant();
        string query = input[(space + 1)..].Trim();
        if (query.Length == 0) return null;

        foreach (var engine in Engines)
        {
            if (engine.Prefixes.Contains(prefix, StringComparer.OrdinalIgnoreCase))
                return (engine, query);
        }
        return null;
    }
}
