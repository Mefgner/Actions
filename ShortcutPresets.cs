using System;
using System.Linq;

namespace Actions;

/// <summary>The primary shortcut, a chord that Windows registers for the app.</summary>
internal sealed record ShortcutPreset(string Id, uint Modifiers, uint Key, string Prefix)
{
    public bool IsOff => Key == 0;
    public string FormatLabel(UiStrings ui) => IsOff ? ui.ShortcutOff : $"{Prefix} + {ui.SpaceKey}";
}

/// <summary>The secondary shortcut, two quick taps of one modifier key.</summary>
internal sealed record DoubleTap(string Id, string KeyName, ushort[] Keys, bool? Extended, ushort[] OwnKeys)
{
    public bool IsOff => Keys.Length == 0;
    public string FormatLabel(UiStrings ui) => IsOff ? ui.ShortcutOff : $"{KeyName} + {KeyName}";
    public bool Matches(ushort key, bool extended) => Keys.Contains(key) && (Extended == null || Extended == extended);
}

/// <summary>Shortcut choices for Settings and the tray, and the order to try when a chord is taken.</summary>
internal static class ShortcutPresets
{
    const uint ModAlt = 0x0001;
    const uint ModControl = 0x0002;
    const uint ModShift = 0x0004;
    const uint ModNoRepeat = 0x4000;
    const uint VkSpace = 0x20;

    public static readonly ShortcutPreset Off = new("off", 0, 0, "");

    public static readonly ShortcutPreset[] All =
    [
        new("alt+space", ModAlt | ModNoRepeat, VkSpace, "Alt"),
        new("ctrl+space", ModControl | ModNoRepeat, VkSpace, "Ctrl"),
        new("ctrl+alt+space", ModControl | ModAlt | ModNoRepeat, VkSpace, "Ctrl + Alt"),
        new("ctrl+shift+space", ModControl | ModShift | ModNoRepeat, VkSpace, "Ctrl + Shift"),
        Off
    ];

    // Raw input reports the plain key and marks the right one as extended. Right Shift is not marked.
    public static readonly DoubleTap[] DoubleTaps =
    [
        new("alt", "Alt", [0x12, 0xA4], false, [0xA4]),
        new("ctrl", "Ctrl", [0x11, 0xA2, 0xA3], null, [0xA2, 0xA3]),
        // Layouts with AltGr press left Ctrl together with it.
        new("altgr", "AltGr", [0x12, 0xA5], true, [0xA5, 0xA2]),
        new("shift", "Shift", [0x10, 0xA0, 0xA1], null, [0xA0, 0xA1]),
        new("off", "", [], null, [])
    ];

    public static ShortcutPreset Default => All[0];

    public static ShortcutPreset Find(string? id) =>
        id == UserSettings.LegacyDoubleAlt ? Off
            : All.FirstOrDefault(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) ?? Default;

    public static DoubleTap FindDoubleTap(string? id) =>
        DoubleTaps.FirstOrDefault(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) ?? DoubleTaps[0];

    /// <summary>
    /// Returns the preferred preset first, then Ctrl+Alt+Space (safest fallback), then remaining presets.
    /// </summary>
    public static ShortcutPreset[] FallbackOrder(ShortcutPreset preferred) =>
        All.Where(p => !p.IsOff)
            .OrderBy(p => p.Id == preferred.Id ? 0 : p.Id == "ctrl+alt+space" ? 1 : 2).ToArray();
}
