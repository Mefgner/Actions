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

        void Pair(string key, string light, string night)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#" + (dark ? night : light)));
            brush.Freeze();
            res[key] = brush;
        }

        Pair("SurfaceBg", "FBFBFA", "191A1C");
        Pair("SurfaceBorder", "D4D4D2", "434447");
        Pair("WindowBackdrop", "F3F3F2", "121214");
        Pair("CardBg", "FBFBFA", "202123");
        Pair("CardBorder", "E1E1DE", "393A3D");
        Pair("PrimaryText", "19191B", "F4F4F3");
        Pair("SecondaryText", "515155", "C3C4C8");
        Pair("MutedText", "67676B", "ADAEB3");
        Pair("RuleColor", "DEDEDD", "38383B");
        Pair("FileChipBg", "EDEDEC", "2B2C2F");
        Pair("RowSelectedBg", "0D121222", "0DFFFFFF");
        Pair("QuietControl", "0D121424", "0EFFFFFF");
        Pair("KeycapBg", "FAFAF9", "414245");
        Pair("KeycapBorder", "C9C9C8", "56575C");
        Pair("KeycapText", "29292B", "F1F1F1");
        Pair("SliderTrackBg", "DCDCD9", "48494C");
        Pair("AccentText", "A6360C", "FFA17C");
        Pair("ActiveEditorBg", "F5F5F4", "27282A");
        Pair("ActiveEditorBorder", "DADAD8", "414246");
        Pair("MicListenBg", "FFEBE3", "49271D");
        Pair("ErrorText", "B73213", "FFA58C");
        Pair("GraphiteAccent", "FE5722", "FF703F");
        Pair("GlassTint", "8AFAFAF8", "882B2B2F");
        Pair("GlassLine", "C5FFFFFF", "6CFFFFFF");
    }
}
