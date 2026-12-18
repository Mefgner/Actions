using System;
using System.Collections.Generic;
using System.Linq;

namespace Actions;

internal enum Command
{
    Downloads,
    Volume,
    VolumeUp,
    VolumeDown,
    Calculator,
    Notepad,
    Settings,
    Sound,
    Microphone,
    Mute,
    Unmute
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
    bool RestoreFocus = false,
    bool SupportsPercent = false,
    int DefaultDelta = 0,
    string? ParameterVerb = null,
    bool ShowOnHome = false)
{
    public Suggestion ToSuggestion(int? percent = null, int? deltaStep = null) =>
        new(this, percent, deltaStep);
}

internal sealed record Suggestion(ActionSpec Spec, int? Percent = null, int? DeltaStep = null)
{
    public Command Id => Spec.Id;
    public string Icon => Spec.Icon;
    public bool RestoreFocus => Spec.RestoreFocus;
    public bool SupportsPercent => Spec.SupportsPercent;
    public int DefaultDelta => Spec.DefaultDelta;
    public bool IsRelativePercent => Spec.DefaultDelta != 0;

    public string Title => Localization.GetActiveActionLocale(Spec.Id)?.Title ?? Spec.Title;
    public string Kind => Localization.GetActiveActionLocale(Spec.Id)?.Kind ?? Spec.Kind;
    public string Verb
    {
        get
        {
            var loc = Localization.GetActiveActionLocale(Spec.Id);
            if (Percent != null || IsRelativePercent)
                return loc?.ParameterVerb ?? Spec.ParameterVerb ?? loc?.DefaultVerb ?? Spec.DefaultVerb;
            return loc?.DefaultVerb ?? Spec.DefaultVerb;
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
            Run: item => WindowsActions.SetVolume(item.Percent!.Value),
            ModelCommand: "SET_AUDIO",
            RestoreFocus: true,
            SupportsPercent: true,
            ParameterVerb: "Apply",
            ShowOnHome: true),

        new(
            Id: Command.VolumeUp,
            Title: "Volume Up",
            Kind: "Audio",
            DefaultVerb: "Apply",
            Icon: "Speaker",
            Aliases: ["volume up", "louder", "turn up volume", "turn up sound", "increase volume", "increase audio", "raise volume", "boost volume", "sound up", "more volume", "more sound"],
            Run: item => WindowsActions.SetVolume(item.Percent!.Value),
            ModelCommand: "INCREASE_AUDIO",
            RestoreFocus: true,
            SupportsPercent: true,
            DefaultDelta: 10,
            ParameterVerb: "Apply"),

        new(
            Id: Command.VolumeDown,
            Title: "Volume Down",
            Kind: "Audio",
            DefaultVerb: "Apply",
            Icon: "Speaker",
            Aliases: ["volume down", "quieter", "softer", "turn down volume", "turn down sound", "decrease volume", "decrease audio", "lower volume", "reduce volume", "sound down", "less volume", "less sound"],
            Run: item => WindowsActions.SetVolume(item.Percent!.Value),
            ModelCommand: "DECREASE_AUDIO",
            RestoreFocus: true,
            SupportsPercent: true,
            DefaultDelta: -10,
            ParameterVerb: "Apply"),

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
            RestoreFocus: true)
    ];

    public static Suggestion[] Home => All.Where(x => x.ShowOnHome).Take(3).Select(x => x.ToSuggestion()).ToArray();

    static readonly Dictionary<string, ActionSpec> ByModelCommand = All
        .Where(x => x.ModelCommand != null)
        .ToDictionary(x => x.ModelCommand!, StringComparer.Ordinal);

    public static ActionSpec? FindByModelCommand(string? name) =>
        name != null && ByModelCommand.TryGetValue(name, out var spec) ? spec : null;
}
