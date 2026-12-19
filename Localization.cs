using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Actions;

internal sealed record UiStrings(
    string Hint,
    string ShortcutHint,
    string TrayOnlyHint,
    string HideTooltip,
    string QueryName,
    string VolumeName,
    string TrayShow,
    string TrayShowShortcut,
    string TrayTooltip,
    string TrayStartWithWindows,
    string TrayAutoListen,
    string TrayVoiceModel,
    string TrayShortcut,
    string TrayLanguage,
    string TraySettings,
    string TrayExit,
    string SpaceKey,
    string ShortcutBusy,
    string ListeningHint,
    string RecognizingHint,
    string MicTooltip,
    string MicStopTooltip,
    string SearchWithFormat,
    string CopiedLabel,
    string OpenLinkTitle,
    string OpenPathTitle,
    string ErrorReadVolume,
    string ErrorExecute,
    string UninstallConfirm,
    string UninstallDone);

internal sealed record ActionLocale(
    string? Title = null,
    string? Kind = null,
    string? DefaultVerb = null,
    string? ParameterVerb = null,
    string[]? Aliases = null,
    string[]? IncreaseAliases = null,
    string[]? DecreaseAliases = null);

internal sealed record SearchLocale(
    Dictionary<string, string>? CharFold = null,
    string[]? LeadingVerbs = null,
    string[]? BlockingWords = null,
    string[]? NegationWords = null,
    string[]? InvalidNumberWords = null,
    string[]? TrailingPrepositions = null,
    string? KeyboardLayout = null,
    string? ScriptChars = null);

internal sealed record LanguagePack(
    string Code,
    string Name,
    UiStrings? Ui = null,
    SearchLocale? Search = null,
    Dictionary<string, ActionLocale>? Actions = null);

/// <summary>
/// English is the built-in primary language.
/// Additional languages live in locales/*.json as optional overlays.
/// </summary>
internal static class Localization
{
    public static readonly UiStrings EnglishUi = new(
        Hint: "What to do?",
        ShortcutHint: "Open  {0}",
        TrayOnlyHint: "Open from the tray icon",
        HideTooltip: "Hide Actions",
        QueryName: "Command",
        VolumeName: "Volume",
        TrayShow: "Show Actions",
        TrayShowShortcut: "Show Actions     {0}",
        TrayTooltip: "Actions  ·  {0}",
        TrayStartWithWindows: "Start with Windows",
        TrayAutoListen: "Auto-listen on open",
        TrayVoiceModel: "Voice model",
        TrayShortcut: "Shortcut",
        TrayLanguage: "Language",
        TraySettings: "Settings...",
        TrayExit: "Quit Actions",
        SpaceKey: "Space",
        ShortcutBusy: "{0} is already used by another app.",
        ListeningHint: "Listening...",
        RecognizingHint: "Recognizing...",
        MicTooltip: "Voice input (Ctrl+M)",
        MicStopTooltip: "Stop listening (Ctrl+M)",
        SearchWithFormat: "Search {0}",
        CopiedLabel: "Copied",
        OpenLinkTitle: "Open Link",
        OpenPathTitle: "Open Path",
        ErrorReadVolume: "Could not read device volume.",
        ErrorExecute: "Could not run the action. Check that the device or app is available.",
        UninstallConfirm: "Uninstall Actions and remove its startup entry and Start Menu shortcut?",
        UninstallDone: "Actions has been uninstalled.");

    static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    static readonly List<LanguagePack> overlays = [];
    static string activeCode = "en";

    static Localization()
    {
        Reload();
    }

    public static IReadOnlyList<LanguagePack> Overlays => overlays;
    public static string ActiveCode => activeCode;
    public static LanguagePack? ActivePack => overlays.FirstOrDefault(p => p.Code.Equals(activeCode, StringComparison.OrdinalIgnoreCase));
    public static UiStrings Ui
    {
        get
        {
            var u = ActivePack?.Ui;
            if (u == null) return EnglishUi;
            return new UiStrings(
                Hint: u.Hint ?? EnglishUi.Hint,
                ShortcutHint: u.ShortcutHint ?? EnglishUi.ShortcutHint,
                TrayOnlyHint: u.TrayOnlyHint ?? EnglishUi.TrayOnlyHint,
                HideTooltip: u.HideTooltip ?? EnglishUi.HideTooltip,
                QueryName: u.QueryName ?? EnglishUi.QueryName,
                VolumeName: u.VolumeName ?? EnglishUi.VolumeName,
                TrayShow: u.TrayShow ?? EnglishUi.TrayShow,
                TrayShowShortcut: u.TrayShowShortcut ?? EnglishUi.TrayShowShortcut,
                TrayTooltip: u.TrayTooltip ?? EnglishUi.TrayTooltip,
                TrayStartWithWindows: u.TrayStartWithWindows ?? EnglishUi.TrayStartWithWindows,
                TrayAutoListen: u.TrayAutoListen ?? EnglishUi.TrayAutoListen,
                TrayVoiceModel: u.TrayVoiceModel ?? EnglishUi.TrayVoiceModel,
                TrayShortcut: u.TrayShortcut ?? EnglishUi.TrayShortcut,
                TrayLanguage: u.TrayLanguage ?? EnglishUi.TrayLanguage,
                TraySettings: u.TraySettings ?? EnglishUi.TraySettings,
                TrayExit: u.TrayExit ?? EnglishUi.TrayExit,
                SpaceKey: u.SpaceKey ?? EnglishUi.SpaceKey,
                ShortcutBusy: u.ShortcutBusy ?? EnglishUi.ShortcutBusy,
                ListeningHint: u.ListeningHint ?? EnglishUi.ListeningHint,
                RecognizingHint: u.RecognizingHint ?? EnglishUi.RecognizingHint,
                MicTooltip: u.MicTooltip ?? EnglishUi.MicTooltip,
                MicStopTooltip: u.MicStopTooltip ?? EnglishUi.MicStopTooltip,
                SearchWithFormat: u.SearchWithFormat ?? EnglishUi.SearchWithFormat,
                CopiedLabel: u.CopiedLabel ?? EnglishUi.CopiedLabel,
                OpenLinkTitle: u.OpenLinkTitle ?? EnglishUi.OpenLinkTitle,
                OpenPathTitle: u.OpenPathTitle ?? EnglishUi.OpenPathTitle,
                ErrorReadVolume: u.ErrorReadVolume ?? EnglishUi.ErrorReadVolume,
                ErrorExecute: u.ErrorExecute ?? EnglishUi.ErrorExecute,
                UninstallConfirm: u.UninstallConfirm ?? EnglishUi.UninstallConfirm,
                UninstallDone: u.UninstallDone ?? EnglishUi.UninstallDone);
        }
    }

    public static string FormatTemplate(string template, string value) =>
        template.Contains("{0}", StringComparison.Ordinal) ? string.Format(template, value) : template;

    public static event Action? LanguageChanged;

    public static string? ProjectRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Actions.csproj")))
            dir = dir.Parent;
        return dir?.FullName;
    }

    public static string? LocalesDirectory()
    {
        var nextToExe = Path.Combine(AppContext.BaseDirectory, "locales");
        if (Directory.Exists(nextToExe)) return nextToExe;
        var root = ProjectRoot();
        if (root != null)
        {
            var inProject = Path.Combine(root, "locales");
            if (Directory.Exists(inProject)) return inProject;
        }
        return null;
    }

    public static void Reload(string? localesDirectory = null)
    {
        overlays.Clear();
        var dir = localesDirectory ?? LocalesDirectory();
        if (dir != null && Directory.Exists(dir))
        {
            foreach (var file in Directory.GetFiles(dir, "*.json").OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var pack = JsonSerializer.Deserialize<LanguagePack>(File.ReadAllText(file), JsonOptions);
                    if (pack != null && !string.IsNullOrWhiteSpace(pack.Code) && !pack.Code.Equals("en", StringComparison.OrdinalIgnoreCase))
                        overlays.Add(pack);
                }
                catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
                {
                    // Ignore malformed third-party pack; English core always stays functional.
                }
            }
        }
        activeCode = LoadSavedLanguage();
        if (activeCode != "en" && ActivePack == null)
            activeCode = "en";
        Search.RebuildRules();
    }

    /// <summary>
    /// Runs work with a temporary overlay set (used by Checks to verify pure English core vs overlays).
    /// </summary>
    internal static void SetOverlaysForTest(IEnumerable<LanguagePack> testOverlays, string code = "en")
    {
        overlays.Clear();
        overlays.AddRange(testOverlays);
        activeCode = code;
        Search.RebuildRules();
    }

    public static void SetLanguage(string code, bool persist = true)
    {
        var normalized = string.IsNullOrWhiteSpace(code) ? "en" : code.Trim().ToLowerInvariant();
        if (normalized != "en" && !overlays.Any(p => p.Code.Equals(normalized, StringComparison.OrdinalIgnoreCase)))
            normalized = "en";
        if (activeCode == normalized) return;
        activeCode = normalized;
        if (persist) SaveLanguage(normalized);
        LanguageChanged?.Invoke();
    }

    public static ActionLocale? GetActiveActionLocale(Command id)
    {
        var actions = ActivePack?.Actions;
        if (actions == null) return null;
        return actions.TryGetValue(id.ToString(), out var loc) ? loc : null;
    }

    public static string[] GetAllAliases(ActionSpec spec) =>
        CollectAliases(spec.Id, spec.Aliases, loc => loc.Aliases);

    public static string[] GetIncreaseAliases(ActionSpec spec) =>
        CollectAliases(spec.Id, spec.IncreaseAliases, loc => loc.IncreaseAliases);

    public static string[] GetDecreaseAliases(ActionSpec spec) =>
        CollectAliases(spec.Id, spec.DecreaseAliases, loc => loc.DecreaseAliases);

    static string[] CollectAliases(Command id, string[]? coreAliases, Func<ActionLocale, string[]?> selector)
    {
        var result = new List<string>();
        if (coreAliases != null) result.AddRange(coreAliases);
        string key = id.ToString();
        foreach (var pack in overlays)
        {
            if (pack.Actions != null && pack.Actions.TryGetValue(key, out var loc))
            {
                var extra = selector(loc);
                if (extra != null) result.AddRange(extra);
            }
        }
        return result.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    static string? SettingsPath()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(appData))
            return Path.Combine(appData, "Actions", "settings.json");
        var root = ProjectRoot() ?? AppContext.BaseDirectory;
        return Path.Combine(root, ".settings.json");
    }

    public static string LoadSavedShortcut() => ReadSetting("shortcut") ?? ShortcutPresets.DefaultId;

    public static void SaveShortcut(string shortcutId) => WriteSetting("shortcut", shortcutId);

    public static bool LoadAutoListen() => !string.Equals(ReadSetting("autoListen"), "false", StringComparison.OrdinalIgnoreCase);

    public static void SaveAutoListen(bool enabled) => WriteSetting("autoListen", enabled ? "true" : "false");

    public static string LoadVoiceModel() => ReadSetting("voiceModel") ?? "base";

    public static void SaveVoiceModel(string modelId) => WriteSetting("voiceModel", modelId);

    public static string LoadSearchEngine() => ReadSetting("searchEngine") ?? WebTools.DefaultEngineId;

    public static void SaveSearchEngine(string engineId) => WriteSetting("searchEngine", engineId);

    public static int LoadMicDeviceIndex() =>
        int.TryParse(ReadSetting("micDevice"), out int idx) ? idx : -1;

    public static void SaveMicDeviceIndex(int deviceId) => WriteSetting("micDevice", deviceId.ToString());

    public static string LoadTheme() => ReadSetting("theme") ?? ThemeManager.DefaultMode;

    public static void SaveTheme(string theme) => WriteSetting("theme", theme);

    static string LoadSavedLanguage() => ReadSetting("language") ?? "en";

    static void SaveLanguage(string code) => WriteSetting("language", code);

    static string? ReadSetting(string key)
    {
        try
        {
            var path = SettingsPath();
            if (path == null || !File.Exists(path)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.TryGetProperty(key, out var prop) && prop.GetString() is string val)
                return val.Trim().ToLowerInvariant();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        return null;
    }

    static void WriteSetting(string key, string value)
    {
        try
        {
            var path = SettingsPath();
            if (path == null) return;
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (File.Exists(path))
            {
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(path));
                    foreach (var prop in doc.RootElement.EnumerateObject())
                    {
                        if (prop.Value.ValueKind == JsonValueKind.String && prop.Value.GetString() is string s)
                            values[prop.Name] = s;
                    }
                }
                catch (JsonException) { }
            }
            values[key] = value;
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, JsonSerializer.Serialize(values));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
