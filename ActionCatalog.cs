using System;
using System.Collections.Generic;
using System.Linq;

namespace Actions;

internal enum Command
{
    Downloads,
    Volume,
    Calculator,
    Notepad,
    Browser,
    Settings,
    Sound,
    Microphone,
    Mute,
    Unmute,
    TaskManager,
    LockScreen,
    CleanClipboard,
    ToggleTheme,
    ActionsSettings,
    // Dynamic / computed actions
    InlineResult,
    OpenUrl,
    OpenPath,
    WebSearch,
    LaunchApp
}

/// <summary>
/// Single source of truth for an action (English core).
/// Translations and extra-language aliases live in locales/*.json overlays.
/// </summary>
internal sealed record ActionSpec(
    Command Id,
    string Title,
    string Kind,
    string DefaultVerb,
    string Icon,
    string[] Aliases,
    Action<Suggestion> Run,
    string? ModelCommand = null,
    string? ModelIncreaseCommand = null,
    string? ModelDecreaseCommand = null,
    string[]? IncreaseAliases = null,
    string[]? DecreaseAliases = null,
    int DefaultStep = 10,
    bool RestoreFocus = false,
    bool SupportsPercent = false,
    bool ShowsCopyFeedback = false,
    string? ParameterVerb = null,
    bool ShowOnHome = false)
{
    public Suggestion ToSuggestion(
        int? percent = null,
        int? delta = null,
        string? titleOverride = null,
        string? subtitle = null,
        string? payload = null,
        string? kindOverride = null,
        string? verbOverride = null) =>
        new(this, percent, delta, titleOverride, subtitle, payload, kindOverride, verbOverride);
}

internal sealed record Suggestion(
    ActionSpec Spec,
    int? Percent = null,
    int? Delta = null,
    string? TitleOverride = null,
    string? Subtitle = null,
    string? Payload = null,
    string? KindOverride = null,
    string? VerbOverride = null)
{
    public Command Id => Spec.Id;
    public string Icon => Spec.Icon;
    public bool RestoreFocus => Spec.RestoreFocus;
    public bool SupportsPercent => Spec.SupportsPercent;
    public bool ShowsCopyFeedback => Spec.ShowsCopyFeedback;
    public bool IsRelativePercent => Delta != null;
    public int? DeltaStep => Delta is int d ? Math.Abs(d) : null;
    public int ResolveRelativePercent(int currentVolume) => Math.Clamp(currentVolume + (Delta ?? 0), 0, 100);

    public string Title => TitleOverride ?? Localization.GetActiveActionLocale(Spec.Id)?.Title ?? Spec.Title;
    public string Kind => KindOverride ?? Localization.GetActiveActionLocale(Spec.Id)?.Kind ?? Spec.Kind;
    public string Verb
    {
        get
        {
            if (VerbOverride != null) return VerbOverride;
            var loc = Localization.GetActiveActionLocale(Spec.Id);
            if (Percent != null && !IsRelativePercent)
                return loc?.ParameterVerb ?? Spec.ParameterVerb ?? loc?.DefaultVerb ?? Spec.DefaultVerb;
            return loc?.DefaultVerb ?? Spec.DefaultVerb;
        }
    }

    public string ApplyVerb
    {
        get
        {
            if (VerbOverride != null) return VerbOverride;
            var loc = Localization.GetActiveActionLocale(Spec.Id);
            return loc?.ParameterVerb ?? Spec.ParameterVerb ?? loc?.DefaultVerb ?? Spec.DefaultVerb;
        }
    }
}

internal static class ActionCatalog
{
    public static readonly ActionSpec[] All =
    [
        new(
            Id: Command.Downloads,
            Title: "Downloads",
            Kind: "Folder",
            DefaultVerb: "Open",
            Icon: "Folder",
            Aliases: ["downloads", "download", "downloaded files"],
            Run: _ => WindowsActions.OpenDownloads(),
            ModelCommand: "OPEN_DOWNLOADS",
            ShowOnHome: true),

        new(
            Id: Command.Volume,
            Title: "Volume",
            Kind: "Audio",
            DefaultVerb: "Adjust",
            Icon: "Speaker",
            Aliases: ["volume", "sound", "audio", "speakers", "volume to"],
            IncreaseAliases: ["volume up", "louder", "turn up volume", "turn up sound", "increase volume", "increase audio", "raise volume", "boost volume", "sound up", "more volume", "more sound"],
            DecreaseAliases: ["volume down", "quieter", "softer", "turn down volume", "turn down sound", "decrease volume", "decrease audio", "lower volume", "reduce volume", "sound down", "less volume", "less sound"],
            Run: item => WindowsActions.SetVolume(item.Percent!.Value),
            ModelCommand: "SET_AUDIO",
            ModelIncreaseCommand: "INCREASE_AUDIO",
            ModelDecreaseCommand: "DECREASE_AUDIO",
            RestoreFocus: true,
            SupportsPercent: true,
            ParameterVerb: "Apply",
            ShowOnHome: true),

        new(
            Id: Command.Calculator,
            Title: "Calculator",
            Kind: "App",
            DefaultVerb: "Open",
            Icon: "Calc",
            Aliases: ["calculator", "calc", "calculate", "math"],
            Run: _ => WindowsActions.OpenSystemApp("calc.exe"),
            ModelCommand: "OPEN_CALCULATOR",
            ShowOnHome: true),

        new(
            Id: Command.Notepad,
            Title: "Notepad",
            Kind: "App",
            DefaultVerb: "Open",
            Icon: "Note",
            Aliases: ["notepad", "notes", "text editor", "editor"],
            Run: _ => WindowsActions.OpenSystemApp("notepad.exe"),
            ModelCommand: "OPEN_EDITOR"),

        new(
            Id: Command.Browser,
            Title: "Web Browser",
            Kind: "App",
            DefaultVerb: "Open",
            Icon: "Globe",
            Aliases: ["browser", "web browser", "internet", "open browser"],
            Run: _ => WindowsActions.OpenDefaultBrowser(),
            ModelCommand: "OPEN_BROWSER"),

        new(
            Id: Command.Settings,
            Title: "Windows Settings",
            Kind: "System",
            DefaultVerb: "Open",
            Icon: "Settings",
            Aliases: ["settings", "windows settings", "windows", "preferences"],
            Run: _ => WindowsActions.OpenShellTarget("ms-settings:"),
            ModelCommand: "OPEN_SETTINGS"),

        new(
            Id: Command.Sound,
            Title: "Sound Settings",
            Kind: "System",
            DefaultVerb: "Open",
            Icon: "Settings",
            Aliases: ["sound settings", "audio settings", "sound", "audio"],
            Run: _ => WindowsActions.OpenShellTarget("ms-settings:sound")),

        new(
            Id: Command.Microphone,
            Title: "Microphone Access",
            Kind: "Privacy",
            DefaultVerb: "Open",
            Icon: "Mic",
            Aliases: ["microphone", "mic", "microphone access", "microphone settings"],
            Run: _ => WindowsActions.OpenShellTarget("ms-settings:privacy-microphone")),

        new(
            Id: Command.Mute,
            Title: "Mute Sound",
            Kind: "Audio",
            DefaultVerb: "Run",
            Icon: "Mute",
            Aliases: ["mute", "mute sound", "mute audio", "turn off sound", "turn off audio", "sound off", "audio off", "no sound", "no audio", "without sound", "silence", "silent", "quiet"],
            Run: _ => WindowsActions.SetMute(true),
            ModelCommand: "MUTE_AUDIO",
            RestoreFocus: true),

        new(
            Id: Command.Unmute,
            Title: "Unmute Sound",
            Kind: "Audio",
            DefaultVerb: "Run",
            Icon: "Speaker",
            Aliases: ["unmute", "unmute sound", "unmute audio", "turn on sound", "turn on audio", "sound on", "audio on", "restore sound", "restore audio"],
            Run: _ => WindowsActions.SetMute(false),
            ModelCommand: "UNMUTE_AUDIO",
            RestoreFocus: true),

        new(
            Id: Command.TaskManager,
            Title: "Task Manager",
            Kind: "System",
            DefaultVerb: "Open",
            Icon: "Settings",
            Aliases: ["task manager", "taskmgr", "processes", "cpu usage"],
            Run: _ => WindowsActions.OpenSystemApp("Taskmgr.exe")),

        new(
            Id: Command.LockScreen,
            Title: "Lock PC",
            Kind: "System",
            DefaultVerb: "Run",
            Icon: "Lock",
            Aliases: ["lock", "lock pc", "lock screen", "lock computer"],
            Run: _ => WindowsActions.LockScreen()),

        new(
            Id: Command.CleanClipboard,
            Title: "Clean Clipboard Formatting",
            Kind: "Clipboard",
            DefaultVerb: "Run",
            Icon: "Note",
            Aliases: ["clean clipboard", "plain text", "strip formatting", "clear formatting"],
            Run: _ => WindowsActions.CleanClipboard(),
            RestoreFocus: true,
            ShowsCopyFeedback: true),

        new(
            Id: Command.ToggleTheme,
            Title: "Toggle Dark / Light Mode",
            Kind: "System",
            DefaultVerb: "Run",
            Icon: "Settings",
            Aliases: ["dark mode", "light mode", "toggle theme", "switch theme"],
            Run: _ => WindowsActions.ToggleWindowsTheme(),
            RestoreFocus: true),

        new(
            Id: Command.ActionsSettings,
            Title: "Actions Settings",
            Kind: "Actions",
            DefaultVerb: "Open",
            Icon: "Settings",
            Aliases: ["actions settings", "actions preferences", "configure actions"],
            Run: _ => WindowsActions.OnOpenSettings?.Invoke())
    ];

    // Dynamic specs (not indexed by static aliases; created on the fly by Search / Palette).
    public static readonly ActionSpec InlineResultSpec = new(
        Id: Command.InlineResult,
        Title: "Result",
        Kind: "Calculate",
        DefaultVerb: "Copy",
        Icon: "Calc",
        Aliases: [],
        Run: item => WindowsActions.CopyToClipboard(item.Payload ?? ""),
        RestoreFocus: true,
        ShowsCopyFeedback: true);

    public static readonly ActionSpec OpenUrlSpec = new(
        Id: Command.OpenUrl,
        Title: "Open Link",
        Kind: "Web",
        DefaultVerb: "Open",
        Icon: "Globe",
        Aliases: [],
        Run: item => WindowsActions.OpenShellTarget(item.Payload!));

    public static readonly ActionSpec OpenPathSpec = new(
        Id: Command.OpenPath,
        Title: "Open Path",
        Kind: "Folder",
        DefaultVerb: "Open",
        Icon: "Folder",
        Aliases: [],
        Run: item => WindowsActions.OpenShellTarget(item.Payload!));

    public static readonly ActionSpec WebSearchSpec = new(
        Id: Command.WebSearch,
        Title: "Web Search",
        Kind: "Web",
        DefaultVerb: "Search",
        Icon: "Search",
        Aliases: [],
        Run: item => WindowsActions.OpenShellTarget(item.Payload!));

    public static readonly ActionSpec LaunchAppSpec = new(
        Id: Command.LaunchApp,
        Title: "App",
        Kind: "App",
        DefaultVerb: "Open",
        Icon: "AppTile",
        Aliases: [],
        Run: item => WindowsActions.OpenShellTarget(item.Payload!));

    public static Suggestion[] Home => All.Where(x => x.ShowOnHome).Take(3).Select(x => x.ToSuggestion()).ToArray();

    // Maps model command name -> (ActionSpec, deltaSign: 0 for direct/set, +1 for increase, -1 for decrease).
    static readonly Dictionary<string, (ActionSpec Spec, int DeltaSign)> ByModelCommand = BuildModelIndex();

    static Dictionary<string, (ActionSpec Spec, int DeltaSign)> BuildModelIndex()
    {
        var map = new Dictionary<string, (ActionSpec, int)>(StringComparer.Ordinal);
        foreach (var spec in All)
        {
            if (spec.ModelCommand != null) map[spec.ModelCommand] = (spec, 0);
            if (spec.ModelIncreaseCommand != null) map[spec.ModelIncreaseCommand] = (spec, +1);
            if (spec.ModelDecreaseCommand != null) map[spec.ModelDecreaseCommand] = (spec, -1);
        }
        return map;
    }

    public static (ActionSpec Spec, int DeltaSign)? FindByModelCommand(string? name) =>
        name != null && ByModelCommand.TryGetValue(name, out var entry) ? entry : null;
}
