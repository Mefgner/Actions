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
    string SpeechEngine,
    string SpeechLanguage,
    string SpeechLanguageAuto,
    string SpeechLanguageRussian,
    string SpeechLanguageEnglish,
    string TrayShortcut,
    string DoubleAlt,
    string DoubleAltOnly,
    string VoiceLabel,
    string RecentFiles,
    string RecentDownloads,
    string ShowFiles,
    string PreviousFiles,
    string NextFiles,
    string QuickActions,
    string PinnedActions,
    string RecentActions,
    string NoRecent,
    string ShowKeys,
    string ShowEffect,
    string SelectLabel,
    string BackLabel,
    string CloseLabel,
    string ChooseFileHint,
    string FileMenu,
    string VolumeEffect,
    string AdjustLabel,
    string Pin,
    string Unpin,
    string PinFull,
    string FileActions,
    string ClearFile,
    string ActionHint,
    string NoFileMatch,
    string MissingFile,
    string TrayLanguage,
    string TraySettings,
    string TrayExit,
    string SpaceKey,
    string ShortcutBusy,
    string ListeningHint,
    string ManualListeningHint,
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
    string[]? DecreaseAliases = null,
    string? Effect = null);

internal sealed record SearchLocale(
    Dictionary<string, string>? CharFold = null,
    Dictionary<string, string[]>? AppAliases = null,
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
        SpeechEngine: "Speech engine",
        SpeechLanguage: "Speech language",
        SpeechLanguageAuto: "Auto",
        SpeechLanguageRussian: "Russian",
        SpeechLanguageEnglish: "English",
        TrayShortcut: "Shortcut",
        DoubleAlt: "Also open with a double tap of left Alt",
        DoubleAltOnly: "Double left Alt only",
        VoiceLabel: "Voice",
        RecentFiles: "Recent files",
        RecentDownloads: "Latest downloads",
        ShowFiles: "Show recent files or latest downloads",
        PreviousFiles: "Scroll back",
        NextFiles: "Scroll forward",
        QuickActions: "Quick actions",
        PinnedActions: "Pinned",
        RecentActions: "Recent",
        NoRecent: "No recent unpinned commands.",
        ShowKeys: "Show keyboard shortcuts",
        ShowEffect: "Show what this command does",
        SelectLabel: "Select",
        BackLabel: "Back",
        CloseLabel: "Close",
        ChooseFileHint: "Select this file to see its actions.",
        FileMenu: "File actions",
        VolumeEffect: "Set the output volume to {0}%.",
        AdjustLabel: "Adjust",
        Pin: "Pin command",
        Unpin: "Unpin command",
        PinFull: "Unpin one of the three commands first.",
        FileActions: "File actions",
        ClearFile: "Remove from query",
        ActionHint: "Action",
        NoFileMatch: "No matching file action",
        MissingFile: "This file is no longer available.",
        TrayLanguage: "Language",
        TraySettings: "Settings...",
        TrayExit: "Quit Actions",
        SpaceKey: "Space",
        ShortcutBusy: "{0} is already used by another app.",
        ListeningHint: "Listening...",
        ManualListeningHint: "Speak, then press Enter",
        RecognizingHint: "Recognizing...",
        MicTooltip: "Voice input (Ctrl+M). Press to start and stop, or hold while speaking",
        MicStopTooltip: "Finish recording (Ctrl+M)",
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
                SpeechEngine: u.SpeechEngine ?? EnglishUi.SpeechEngine,
                SpeechLanguage: u.SpeechLanguage ?? EnglishUi.SpeechLanguage,
                SpeechLanguageAuto: u.SpeechLanguageAuto ?? EnglishUi.SpeechLanguageAuto,
                SpeechLanguageRussian: u.SpeechLanguageRussian ?? EnglishUi.SpeechLanguageRussian,
                SpeechLanguageEnglish: u.SpeechLanguageEnglish ?? EnglishUi.SpeechLanguageEnglish,
                TrayShortcut: u.TrayShortcut ?? EnglishUi.TrayShortcut,
                DoubleAlt: u.DoubleAlt ?? EnglishUi.DoubleAlt,
                DoubleAltOnly: u.DoubleAltOnly ?? EnglishUi.DoubleAltOnly,
                VoiceLabel: u.VoiceLabel ?? EnglishUi.VoiceLabel,
                RecentFiles: u.RecentFiles ?? EnglishUi.RecentFiles,
                RecentDownloads: u.RecentDownloads ?? EnglishUi.RecentDownloads,
                ShowFiles: u.ShowFiles ?? EnglishUi.ShowFiles,
                PreviousFiles: u.PreviousFiles ?? EnglishUi.PreviousFiles,
                NextFiles: u.NextFiles ?? EnglishUi.NextFiles,
                QuickActions: u.QuickActions ?? EnglishUi.QuickActions,
                PinnedActions: u.PinnedActions ?? EnglishUi.PinnedActions,
                RecentActions: u.RecentActions ?? EnglishUi.RecentActions,
                NoRecent: u.NoRecent ?? EnglishUi.NoRecent,
                ShowKeys: u.ShowKeys ?? EnglishUi.ShowKeys,
                ShowEffect: u.ShowEffect ?? EnglishUi.ShowEffect,
                SelectLabel: u.SelectLabel ?? EnglishUi.SelectLabel,
                BackLabel: u.BackLabel ?? EnglishUi.BackLabel,
                CloseLabel: u.CloseLabel ?? EnglishUi.CloseLabel,
                ChooseFileHint: u.ChooseFileHint ?? EnglishUi.ChooseFileHint,
                FileMenu: u.FileMenu ?? EnglishUi.FileMenu,
                VolumeEffect: u.VolumeEffect ?? EnglishUi.VolumeEffect,
                AdjustLabel: u.AdjustLabel ?? EnglishUi.AdjustLabel,
                Pin: u.Pin ?? EnglishUi.Pin,
                Unpin: u.Unpin ?? EnglishUi.Unpin,
                PinFull: u.PinFull ?? EnglishUi.PinFull,
                FileActions: u.FileActions ?? EnglishUi.FileActions,
                ClearFile: u.ClearFile ?? EnglishUi.ClearFile,
                ActionHint: u.ActionHint ?? EnglishUi.ActionHint,
                NoFileMatch: u.NoFileMatch ?? EnglishUi.NoFileMatch,
                MissingFile: u.MissingFile ?? EnglishUi.MissingFile,
                TrayLanguage: u.TrayLanguage ?? EnglishUi.TrayLanguage,
                TraySettings: u.TraySettings ?? EnglishUi.TraySettings,
                TrayExit: u.TrayExit ?? EnglishUi.TrayExit,
                SpaceKey: u.SpaceKey ?? EnglishUi.SpaceKey,
                ShortcutBusy: u.ShortcutBusy ?? EnglishUi.ShortcutBusy,
                ListeningHint: u.ListeningHint ?? EnglishUi.ListeningHint,
                ManualListeningHint: u.ManualListeningHint ?? EnglishUi.ManualListeningHint,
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

    public static bool LoadDoubleAltEnabled() => !string.Equals(ReadSetting("doubleAltEnabled"), "false", StringComparison.OrdinalIgnoreCase);

    public static void SaveDoubleAltEnabled(bool enabled) => WriteSetting("doubleAltEnabled", enabled ? "true" : "false");

    public static bool ShowFiles => !string.Equals(ReadSetting("showFiles"), "false", StringComparison.OrdinalIgnoreCase);
    public static void SaveShowFiles(bool value) => WriteSetting("showFiles", value ? "true" : "false");
    public static string LoadPins() => ReadSetting("pins") ?? "";
    public static void SavePins(string ids) => WriteSetting("pins", ids);

    public static string LoadVoiceModel() => ReadSetting("voiceModel") ?? "base";

    public static void SaveVoiceModel(string modelId) => WriteSetting("voiceModel", modelId);

    public static string LoadSpeechEngine() => ReadSetting("speechEngine") == "parakeet" ? "parakeet" : "whisper";

    public static void SaveSpeechEngine(string engine) => WriteSetting("speechEngine", engine);

    public static string LoadSpeechLanguage()
    {
        var language = ReadSetting("speechLanguage");
        return language is "ru" or "en" ? language : "auto";
    }

    public static void SaveSpeechLanguage(string language) => WriteSetting("speechLanguage", language);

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
