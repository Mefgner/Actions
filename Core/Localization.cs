using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Actions;

internal sealed record UiStrings
{
    public string Hint { get; init; } = "What to do?";
    public string ShortcutHint { get; init; } = "Open  {0}";
    public string TrayOnlyHint { get; init; } = "Open from the tray icon";
    public string HideTooltip { get; init; } = "Hide Actions";
    public string QueryName { get; init; } = "Command";
    public string VolumeName { get; init; } = "Volume";
    public string TrayShow { get; init; } = "Show Actions";
    public string TrayShowShortcut { get; init; } = "Show Actions     {0}";
    public string TrayTooltip { get; init; } = "Actions  ·  {0}";
    public string TrayStartWithWindows { get; init; } = "Start with Windows";
    public string TrayAutoListen { get; init; } = "Auto-listen on open";
    public string TrayVoiceModel { get; init; } = "Voice model";
    public string TrayShortcut { get; init; } = "Shortcut";
    public string DoubleAlt { get; init; } = "Also open with a double tap of left Alt";
    public string DoubleAltOnly { get; init; } = "Double left Alt only";
    public string VoiceLabel { get; init; } = "Voice";
    public string RecentFiles { get; init; } = "Recent files";
    public string RecentDownloads { get; init; } = "Latest downloads";
    public string ShowFiles { get; init; } = "Show recent files or latest downloads";
    public string PreviousFiles { get; init; } = "Scroll back";
    public string NextFiles { get; init; } = "Scroll forward";
    public string QuickActions { get; init; } = "Quick actions";
    public string PinnedActions { get; init; } = "Pinned";
    public string RecentActions { get; init; } = "Recent";
    public string NoRecent { get; init; } = "No recent unpinned commands.";
    public string ShowKeys { get; init; } = "Show keyboard shortcuts";
    public string ShowEffect { get; init; } = "Show what this command does";
    public string SelectLabel { get; init; } = "Select";
    public string BackLabel { get; init; } = "Back";
    public string CloseLabel { get; init; } = "Close";
    public string ChooseFileHint { get; init; } = "Select this file to see its actions.";
    public string FileMenu { get; init; } = "File actions";
    public string VolumeEffect { get; init; } = "Set the output volume to {0}%.";
    public string AdjustLabel { get; init; } = "Adjust";
    public string Pin { get; init; } = "Pin command";
    public string Unpin { get; init; } = "Unpin command";
    public string PinFull { get; init; } = "Unpin one of the three commands first.";
    public string FileActions { get; init; } = "File actions";
    public string ClearFile { get; init; } = "Remove from query";
    public string ActionHint { get; init; } = "Action";
    public string NoFileMatch { get; init; } = "No matching file action";
    public string MissingFile { get; init; } = "This file is no longer available.";
    public string TrayLanguage { get; init; } = "Language";
    public string TraySettings { get; init; } = "Settings...";
    public string TrayExit { get; init; } = "Quit Actions";
    public string SpaceKey { get; init; } = "Space";
    public string ShortcutBusy { get; init; } = "{0} is already used by another app.";
    public string ListeningHint { get; init; } = "Listening...";
    public string ManualListeningHint { get; init; } = "Speak, then press Enter";
    public string RecognizingHint { get; init; } = "Recognizing...";
    public string MicTooltip { get; init; } = "Voice input (Ctrl+M). Press to start and stop, or hold while speaking";
    public string MicStopTooltip { get; init; } = "Finish recording (Ctrl+M)";
    public string SearchWithFormat { get; init; } = "Search {0}";
    public string CopiedLabel { get; init; } = "Copied";
    public string OpenLinkTitle { get; init; } = "Open Link";
    public string OpenPathTitle { get; init; } = "Open Path";
    public string ErrorReadVolume { get; init; } = "Could not read device volume.";
    public string ErrorExecute { get; init; } = "Could not run the action. Check that the device or app is available.";
    public string UninstallConfirm { get; init; } = "Uninstall Actions and remove its startup entry and Start Menu shortcut?";
    public string UninstallDone { get; init; } = "Actions has been uninstalled.";
}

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
    Dictionary<string, string>? Transliteration = null,
    string[]? HiddenApps = null,
    string[]? LeadingVerbs = null,
    string[]? FormulaPrefixes = null,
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

/// <summary>Loads language packs from locales/*.json over the English core and resolves UI strings and aliases.</summary>
/// <remarks>
/// Add a UI string as one UiStrings property with its English text, then translate it in locales/*.json.
/// The active language changes only what the user sees. Aliases and grammar of every loaded pack stay searchable.
/// </remarks>
internal static class Localization
{
    public static readonly UiStrings EnglishUi = new();

    static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { KeepEnglishForNulls } }
    };

    // A pack may leave a string out or set it to null. Both fall back to English.
    static void KeepEnglishForNulls(JsonTypeInfo type)
    {
        if (type.Type != typeof(UiStrings)) return;
        foreach (var property in type.Properties)
            if (property.Set is { } set)
                property.Set = (target, value) => { if (value != null) set(target, value); };
    }

    static readonly List<LanguagePack> overlays = [];
    static string activeCode = "en";

    static Localization()
    {
        Reload();
    }

    public static IReadOnlyList<LanguagePack> Overlays => overlays;
    public static string ActiveCode => activeCode;
    public static LanguagePack? ActivePack => overlays.FirstOrDefault(p => p.Code.Equals(activeCode, StringComparison.OrdinalIgnoreCase));
    public static UiStrings Ui => ActivePack?.Ui ?? EnglishUi;

    public static string FormatTemplate(string template, string value) =>
        template.Contains("{0}", StringComparison.Ordinal) ? string.Format(template, value) : template;

    public static event Action? LanguageChanged;

    /// <summary>Raised when the set of loaded packs changes. Every pack stays searchable whichever language is active.</summary>
    public static event Action? OverlaysChanged;

    public static string? LocalesDirectory()
    {
        var nextToExe = Path.Combine(AppContext.BaseDirectory, "locales");
        if (Directory.Exists(nextToExe)) return nextToExe;
        var root = AppPaths.ProjectRoot();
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
        activeCode = UserSettings.LoadLanguage() ?? "en";
        if (activeCode != "en" && ActivePack == null)
            activeCode = "en";
        OverlaysChanged?.Invoke();
    }

    /// <summary>
    /// Runs work with a temporary overlay set (used by Checks to verify pure English core vs overlays).
    /// </summary>
    internal static void SetOverlaysForTest(IEnumerable<LanguagePack> testOverlays, string code = "en")
    {
        overlays.Clear();
        overlays.AddRange(testOverlays);
        activeCode = code;
        OverlaysChanged?.Invoke();
    }

    public static void SetLanguage(string code, bool persist = true)
    {
        var normalized = string.IsNullOrWhiteSpace(code) ? "en" : code.Trim().ToLowerInvariant();
        if (normalized != "en" && !overlays.Any(p => p.Code.Equals(normalized, StringComparison.OrdinalIgnoreCase)))
            normalized = "en";
        if (activeCode == normalized) return;
        activeCode = normalized;
        if (persist) UserSettings.SaveLanguage(normalized);
        LanguageChanged?.Invoke();
    }

    public static ActionLocale? GetActiveActionLocale(string actionId)
    {
        var actions = ActivePack?.Actions;
        if (actions == null) return null;
        return actions.TryGetValue(actionId, out var loc) ? loc : null;
    }

    /// <summary>Returns the English aliases plus those of every loaded pack.</summary>
    public static string[] CollectAliases(string actionId, string[]? coreAliases, Func<ActionLocale, string[]?> selector)
    {
        var result = new List<string>();
        if (coreAliases != null) result.AddRange(coreAliases);
        foreach (var pack in overlays)
        {
            if (pack.Actions != null && pack.Actions.TryGetValue(actionId, out var loc))
            {
                var extra = selector(loc);
                if (extra != null) result.AddRange(extra);
            }
        }
        return result.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }
}
