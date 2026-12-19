using System;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace Actions;

/// <summary>
/// Manages System (Auto) / Light / Dark visual theme via WPF Application resources.
/// </summary>
internal static class ThemeManager
{
    public const string DefaultMode = "system";

    public static bool IsSystemDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", writable: false);
            return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch { return false; }
    }

    public static bool ResolveDark(string? mode = null)
    {
        var m = (mode ?? Localization.LoadTheme()).Trim().ToLowerInvariant();
        return m switch
        {
            "dark" => true,
            "light" => false,
            _ => IsSystemDark()
        };
    }

    public static void Apply(string? mode = null)
    {
        var app = Application.Current;
        if (app == null) return;
        bool dark = ResolveDark(mode);
        var res = app.Resources;

        if (dark)
        {
            SetBrush(res, "SurfaceBg", 0x1D, 0x20, 0x29);
            SetBrush(res, "SurfaceBorder", 0x31, 0x36, 0x45);
            SetBrush(res, "WindowBackdrop", 0x16, 0x19, 0x21);
            SetBrush(res, "CardBg", 0x23, 0x27, 0x33);
            SetBrush(res, "CardBorder", 0x34, 0x3A, 0x4A);
            SetBrush(res, "PrimaryText", 0xEE, 0xF1, 0xF8);
            SetBrush(res, "SecondaryText", 0x99, 0xA2, 0xB5);
            SetBrush(res, "MutedText", 0x85, 0x8F, 0xA3);
            SetBrush(res, "RuleColor", 0x2D, 0x32, 0x40);
            SetBrush(res, "RowSelectedBg", 0x2A, 0x2F, 0x3E);
            SetBrush(res, "RowHoverBg", 0x25, 0x29, 0x36);
            SetBrush(res, "KeycapBg", 0x27, 0x2C, 0x39);
            SetBrush(res, "KeycapBorder", 0x3B, 0x42, 0x54);
            SetBrush(res, "KeycapText", 0xB2, 0xBA, 0xCC);
            SetBrush(res, "SliderTrackBg", 0x34, 0x3A, 0x4B);
            SetBrush(res, "AccentText", 0xA7, 0x8B, 0xFA);
            SetBrush(res, "ActiveEditorBg", 0x27, 0x23, 0x3D);
            SetBrush(res, "ActiveEditorBorder", 0x4B, 0x3E, 0x82);
            SetBrush(res, "MicListenBg", 0x3A, 0x22, 0x22);
            SetBrush(res, "MicListenBorder", 0x7A, 0x37, 0x32);
            SetBrush(res, "ErrorText", 0xF8, 0x85, 0x72);
        }
        else
        {
            SetBrush(res, "SurfaceBg", 0xFE, 0xFE, 0xFF);
            SetBrush(res, "SurfaceBorder", 0xE0, 0xE2, 0xE9);
            SetBrush(res, "WindowBackdrop", 0xF6, 0xF7, 0xFA);
            SetBrush(res, "CardBg", 0xF7, 0xF8, 0xFB);
            SetBrush(res, "CardBorder", 0xE8, 0xEB, 0xF2);
            SetBrush(res, "PrimaryText", 0x1F, 0x23, 0x30);
            SetBrush(res, "SecondaryText", 0x59, 0x62, 0x76);
            SetBrush(res, "MutedText", 0x74, 0x7E, 0x90);
            SetBrush(res, "RuleColor", 0xEC, 0xEE, 0xF2);
            SetBrush(res, "RowSelectedBg", 0xEE, 0xF1, 0xF7);
            SetBrush(res, "RowHoverBg", 0xF6, 0xF7, 0xF9);
            SetBrush(res, "KeycapBg", 0xF9, 0xFA, 0xFC);
            SetBrush(res, "KeycapBorder", 0xDB, 0xDF, 0xE6);
            SetBrush(res, "KeycapText", 0x69, 0x71, 0x83);
            SetBrush(res, "SliderTrackBg", 0xE6, 0xE9, 0xF0);
            SetBrush(res, "AccentText", 0x67, 0x44, 0xD4);
            SetBrush(res, "ActiveEditorBg", 0xF4, 0xF1, 0xFF);
            SetBrush(res, "ActiveEditorBorder", 0xD7, 0xCC, 0xFA);
            SetBrush(res, "MicListenBg", 0xFF, 0xF1, 0xEE);
            SetBrush(res, "MicListenBorder", 0xF6, 0xB8, 0xAB);
            SetBrush(res, "ErrorText", 0xB2, 0x3F, 0x2B);
        }
    }

    static void SetBrush(ResourceDictionary res, string key, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        res[key] = brush;
    }
}
