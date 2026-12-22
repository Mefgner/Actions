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
    LaunchApp,
    CopyFile,
    RevealFile,
    OpenFile,
    File
}

/// <summary>
/// Single source of truth for an action (English core).
/// Translations and extra-language aliases live in locales/*.json overlays.
/// NeedsVerb: a query must contain the first word of some alias. The object alone ("screen") is no request.
/// OpensCard: Enter shows the item with its own actions instead of running anything.
/// </summary>
internal sealed record ActionSpec(
    Command Id,
    string Title,
    string Kind,
    string DefaultVerb,
    string Icon,
    string[] Aliases,
    Action<IDesktop, Suggestion> Run,
    string? ModelCommand = null,
    string? ModelIncreaseCommand = null,
    string? ModelDecreaseCommand = null,
    string[]? IncreaseAliases = null,
    string[]? DecreaseAliases = null,
    int DefaultStep = 10,
    bool RestoreFocus = false,
    bool SupportsPercent = false,
    bool NeedsVerb = false,
    bool ShowsCopyFeedback = false,
    bool StaysOpen = false, // The effect is visible at once and the same row undoes it
    string? ParameterVerb = null,
    bool ShowOnHome = false,
    bool OpensCard = false,
    string Effect = "")
{
    public string[] AllAliases() => Localization.CollectAliases(Id.ToString(), Aliases, loc => loc.Aliases);
    public string[] AllIncreaseAliases() => Localization.CollectAliases(Id.ToString(), IncreaseAliases, loc => loc.IncreaseAliases);
    public string[] AllDecreaseAliases() => Localization.CollectAliases(Id.ToString(), DecreaseAliases, loc => loc.DecreaseAliases);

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
    public string Effect => Localization.GetActiveActionLocale(Id.ToString())?.Effect ?? Spec.Effect;
    public bool RestoreFocus => Spec.RestoreFocus;
    public bool SupportsPercent => Spec.SupportsPercent;
    public bool ShowsCopyFeedback => Spec.ShowsCopyFeedback;
    public bool StaysOpen => Spec.StaysOpen;
    public bool OpensCard => Spec.OpensCard;
    public bool IsRelativePercent => Delta != null;
    public int? DeltaStep => Delta is int d ? Math.Abs(d) : null;
    public int ResolveRelativePercent(int currentVolume) => Math.Clamp(currentVolume + (Delta ?? 0), 0, 100);

    public string Title => TitleOverride ?? Localization.GetActiveActionLocale(Spec.Id.ToString())?.Title ?? Spec.Title;
    public string Kind => KindOverride ?? Localization.GetActiveActionLocale(Spec.Id.ToString())?.Kind ?? Spec.Kind;
    public string Verb
    {
        get
        {
            if (VerbOverride != null) return VerbOverride;
            var loc = Localization.GetActiveActionLocale(Spec.Id.ToString());
            if (Percent != null || IsRelativePercent)
                return loc?.ParameterVerb ?? Spec.ParameterVerb ?? loc?.DefaultVerb ?? Spec.DefaultVerb;
            return loc?.DefaultVerb ?? Spec.DefaultVerb;
        }
    }

    public string ApplyVerb
    {
        get
        {
            if (VerbOverride != null) return VerbOverride;
            var loc = Localization.GetActiveActionLocale(Spec.Id.ToString());
            return loc?.ParameterVerb ?? Spec.ParameterVerb ?? loc?.DefaultVerb ?? Spec.DefaultVerb;
        }
    }
}

/// <summary>Every built-in action: title, aliases, model commands, focus policy and what runs.</summary>
/// <remarks>
/// Declare behavior on ActionSpec instead of switching on Command elsewhere.
/// Order matters: position in All breaks ties in search ranking.
/// Command names are keys in locales/*.json and history.json. Renaming one drops its translations and usage history.
/// </remarks>
internal static class ActionCatalog
{
    public static readonly ActionSpec[] All =
    [
        new(
            Id: Command.Downloads,
            Effect: "Open the Downloads folder in File Explorer.",
            Title: "Downloads",
            Kind: "Folder",
            DefaultVerb: "Open",
            Icon: "Folder",
            Aliases: ["downloads", "download", "downloaded files"],
            Run: (os, _) => os.OpenDownloads(),
            ModelCommand: "OPEN_DOWNLOADS",
            ShowOnHome: true),

        new(
            Id: Command.Volume,
            Effect: "Change the volume with a slider.",
            Title: "Volume",
            Kind: "Audio",
            DefaultVerb: "Adjust",
            Icon: "Speaker",
            Aliases: ["volume", "sound", "audio", "speakers", "volume to"],
            IncreaseAliases: ["volume up", "louder", "turn up volume", "turn up sound", "increase volume", "increase audio", "raise volume", "boost volume", "sound up", "more volume", "more sound"],
            DecreaseAliases: ["volume down", "quieter", "softer", "turn down volume", "turn down sound", "decrease volume", "decrease audio", "lower volume", "reduce volume", "sound down", "less volume", "less sound"],
            Run: (os, item) => os.SetVolume(item.Percent!.Value),
            ModelCommand: "SET_AUDIO",
            ModelIncreaseCommand: "INCREASE_AUDIO",
            ModelDecreaseCommand: "DECREASE_AUDIO",
            RestoreFocus: true,
            SupportsPercent: true,
            ParameterVerb: "Apply",
            ShowOnHome: true),

        new(
            Id: Command.Calculator,
            Effect: "Open the calculator for a new calculation.",
            Title: "Calculator",
            Kind: "App",
            DefaultVerb: "Open",
            Icon: "Calc",
            Aliases: ["calculator", "calc", "calculate", "math"],
            Run: (os, _) => os.OpenSystemApp("calc.exe"),
            ModelCommand: "OPEN_CALCULATOR",
            ShowOnHome: true),

        new(
            Id: Command.Notepad,
            Effect: "Open Notepad to write or edit text.",
            Title: "Notepad",
            Kind: "App",
            DefaultVerb: "Open",
            Icon: "Note",
            Aliases: ["notepad", "notes", "text editor", "editor"],
            Run: (os, _) => os.OpenSystemApp("notepad.exe"),
            ModelCommand: "OPEN_EDITOR"),

        new(
            Id: Command.Browser,
            Effect: "Launch your default web browser.",
            Title: "Web Browser",
            Kind: "App",
            DefaultVerb: "Open",
            Icon: "Globe",
            Aliases: ["browser", "web browser", "internet", "open browser"],
            Run: (os, _) => os.OpenDefaultBrowser(),
            ModelCommand: "OPEN_BROWSER"),

        new(
            Id: Command.Settings,
            Effect: "Open system settings.",
            Title: "Windows Settings",
            Kind: "System",
            DefaultVerb: "Open",
            Icon: "Settings",
            Aliases: ["settings", "windows settings", "windows", "preferences"],
            Run: (os, _) => os.OpenShellTarget("ms-settings:"),
            ModelCommand: "OPEN_SETTINGS"),

        new(
            Id: Command.Sound,
            Effect: "Choose an audio device or change its settings.",
            Title: "Sound Settings",
            Kind: "System",
            DefaultVerb: "Open",
            Icon: "Settings",
            Aliases: ["sound settings", "audio settings", "sound", "audio"],
            Run: (os, _) => os.OpenShellTarget("ms-settings:sound")),

        new(
            Id: Command.Microphone,
            Effect: "Review which apps can access the microphone.",
            Title: "Microphone Access",
            Kind: "Privacy",
            DefaultVerb: "Open",
            Icon: "Mic",
            Aliases: ["microphone", "mic", "microphone access", "microphone settings"],
            Run: (os, _) => os.OpenShellTarget("ms-settings:privacy-microphone")),

        new(
            Id: Command.Mute,
            Effect: "Mute the default output device.",
            Title: "Mute Sound",
            Kind: "Audio",
            DefaultVerb: "Run",
            Icon: "Mute",
            Aliases: ["mute", "mute sound", "mute audio", "turn off sound", "turn off audio", "sound off", "audio off", "no sound", "no audio", "without sound", "silence", "silent", "quiet"],
            Run: (os, _) => os.SetMute(true),
            ModelCommand: "MUTE_AUDIO",
            RestoreFocus: true),

        new(
            Id: Command.Unmute,
            Effect: "Unmute the default output device.",
            Title: "Unmute Sound",
            Kind: "Audio",
            DefaultVerb: "Run",
            Icon: "Speaker",
            Aliases: ["unmute", "unmute sound", "unmute audio", "turn on sound", "turn on audio", "sound on", "audio on", "restore sound", "restore audio"],
            Run: (os, _) => os.SetMute(false),
            ModelCommand: "UNMUTE_AUDIO",
            RestoreFocus: true),

        new(
            Id: Command.TaskManager,
            Effect: "View running apps and resource usage.",
            Title: "Task Manager",
            Kind: "System",
            DefaultVerb: "Open",
            Icon: "Settings",
            Aliases: ["task manager", "taskmgr", "processes", "cpu usage"],
            Run: (os, _) => os.OpenSystemApp("Taskmgr.exe")),

        new(
            Id: Command.LockScreen,
            Effect: "Your apps will stay open while the PC is locked.",
            Title: "Lock PC",
            Kind: "System",
            DefaultVerb: "Run",
            Icon: "Lock",
            Aliases: ["lock", "lock pc", "lock screen", "lock computer", "lock the screen", "lock my pc", "lock laptop", "lock windows"],
            Run: (os, _) => os.LockScreen(),
            NeedsVerb: true),

        new(
            Id: Command.CleanClipboard,
            Effect: "Replace the clipboard contents with plain text.",
            Title: "Clean Clipboard Formatting",
            Kind: "Clipboard",
            DefaultVerb: "Run",
            Icon: "Note",
            Aliases: ["clean clipboard", "plain text", "strip formatting", "clear formatting"],
            Run: (os, _) => os.CleanClipboard(),
            RestoreFocus: true,
            ShowsCopyFeedback: true),

        new(
            Id: Command.ToggleTheme,
            Effect: "Switch the system and app colors between light and dark.",
            Title: "Toggle Dark / Light Mode",
            Kind: "System",
            DefaultVerb: "Run",
            Icon: "Settings",
            Aliases: ["dark mode", "light mode", "toggle theme", "switch theme"],
            Run: (os, _) => os.ToggleWindowsTheme(),
            RestoreFocus: true,
            StaysOpen: true),

        new(
            Id: Command.ActionsSettings,
            Effect: "Change shortcuts, appearance and search settings.",
            Title: "Actions Settings",
            Kind: "Actions",
            DefaultVerb: "Open",
            Icon: "Settings",
            Aliases: ["actions settings", "actions preferences", "configure actions", "hotkeys", "keyboard shortcuts"],
            Run: (os, _) => os.OpenAppSettings())
    ];

    // Dynamic specs (not indexed by static aliases; created on the fly by Search / Palette).
    public static readonly ActionSpec InlineResultSpec = new(
        Id: Command.InlineResult,
        Effect: "Copy the result to the clipboard.",
        Title: "Result",
        Kind: "Calculate",
        DefaultVerb: "Copy",
        Icon: "Calc",
        Aliases: [],
        Run: (os, item) => os.CopyToClipboard(item.Payload ?? ""),
        RestoreFocus: true,
        ShowsCopyFeedback: true);

    public static readonly ActionSpec OpenUrlSpec = new(
        Id: Command.OpenUrl,
        Effect: "Open the link in your default browser.",
        Title: "Open Link",
        Kind: "Web",
        DefaultVerb: "Open",
        Icon: "Globe",
        Aliases: [],
        Run: (os, item) => os.OpenShellTarget(item.Payload!));

    public static readonly ActionSpec OpenPathSpec = new(
        Id: Command.OpenPath,
        Effect: "Open the selected path with its default app.",
        Title: "Open Path",
        Kind: "Folder",
        DefaultVerb: "Open",
        Icon: "Folder",
        Aliases: [],
        Run: (os, item) => os.OpenShellTarget(item.Payload!));

    public static readonly ActionSpec WebSearchSpec = new(
        Id: Command.WebSearch,
        Effect: "Send this query to your selected search engine.",
        Title: "Web Search",
        Kind: "Web",
        DefaultVerb: "Search",
        Icon: "Search",
        Aliases: [],
        Run: (os, item) => os.OpenShellTarget(item.Payload!));

    public static readonly ActionSpec LaunchAppSpec = new(
        Id: Command.LaunchApp,
        Effect: "Launch the selected application.",
        Title: "App",
        Kind: "App",
        DefaultVerb: "Open",
        Icon: "AppTile",
        Aliases: [],
        Run: (os, item) => os.OpenShellTarget(item.Payload!));

    public static readonly ActionSpec FileSpec = new(
        Id: Command.File,
        Effect: "Choose what to do with this file.",
        Title: "File",
        Kind: "File",
        DefaultVerb: "Actions",
        Icon: "File",
        Aliases: [],
        Run: (_, _) => { },
        OpensCard: true);

    public static Suggestion[] Home => All.Where(x => x.ShowOnHome).Take(3).Select(x => x.ToSuggestion()).ToArray();

    // These actions are scoped to a selected file and never participate in global search.
    static readonly ActionSpec[] FileCommands =
    [
        new(Command.CopyFile, "Copy file", "Clipboard", "Copy", "Copy", ["clipboard"],
            (os, item) => os.CopyFile(item.Payload!), RestoreFocus: true, ShowsCopyFeedback: true, Effect: "Paste this file into another window after copying."),
        new(Command.OpenFile, "Open file", "File", "Open", "Open", ["launch"],
            (os, item) => os.OpenShellTarget(item.Payload!), Effect: "Open the file with its default app."),
        new(Command.RevealFile, "Show in folder", "Explorer", "Show", "Folder", ["reveal", "explorer", "location"],
            (os, item) => os.RevealFile(item.Payload!), Effect: "Select the file in File Explorer.")
    ];

    public static Suggestion[] ForFile(string path, string query)
    {
        var terms = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return FileCommands.Where(spec =>
        {
            var loc = Localization.GetActiveActionLocale(spec.Id.ToString());
            var text = string.Join(' ', new[] { spec.Title, spec.Kind, loc?.Title, loc?.Kind, loc?.DefaultVerb }
                .Concat(spec.Aliases).Concat(loc?.Aliases ?? []));
            return terms.All(term => text.Contains(term, StringComparison.OrdinalIgnoreCase));
        }).Select(spec => spec.ToSuggestion(payload: path)).ToArray();
    }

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
