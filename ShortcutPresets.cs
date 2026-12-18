using System;
using System.Linq;

namespace Actions;

internal sealed record ShortcutPreset(string Id, uint Modifiers, uint Key, string Prefix)
{
    public string FormatLabel(UiStrings ui) => $"{Prefix} + {ui.SpaceKey}";
}

internal static class ShortcutPresets
{
    const uint ModAlt = 0x0001;
    const uint ModControl = 0x0002;
    const uint ModNoRepeat = 0x4000;
    const uint VkSpace = 0x20;

    public const string DefaultId = "alt+space";

    public static readonly ShortcutPreset[] All =
    [
        new("alt+space", ModAlt | ModNoRepeat, VkSpace, "Alt"),
        new("ctrl+space", ModControl | ModNoRepeat, VkSpace, "Ctrl"),
        new("ctrl+alt+space", ModControl | ModAlt | ModNoRepeat, VkSpace, "Ctrl + Alt")
    ];

    public static ShortcutPreset Default => All[0];

    public static ShortcutPreset Find(string? id) =>
        All.FirstOrDefault(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) ?? Default;

    /// <summary>
    /// Returns the preferred preset first, then Ctrl+Alt+Space (safest fallback), then remaining presets.
    /// </summary>
    public static ShortcutPreset[] FallbackOrder(ShortcutPreset preferred) =>
        All.OrderBy(p => p.Id == preferred.Id ? 0 : p.Id == "ctrl+alt+space" ? 1 : 2).ToArray();
}
