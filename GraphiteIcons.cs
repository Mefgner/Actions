using System.Collections.Generic;
using System.Windows.Media;

namespace Actions;

// Neutral line icons share one stroke and theme brush in the row template.
/// <summary>Command glyphs as vector geometry on a 24-unit grid.</summary>
internal static class GraphiteIcons
{
    static readonly Dictionary<string, Geometry> glyphs = new()
    {
        ["Folder"] = Icon("M2,7 Q2,4 5,4 H10 L13,7 H19 Q22,7 22,10 V17 Q22,20 19,20 H5 Q2,20 2,17 Z"),
        ["Speaker"] = Icon("M2,9 H6 L11,5 V19 L6,15 H2 Z M15,8 Q19,12 15,16 M18,5 Q25,12 18,19"),
        ["Mute"] = Icon("M2,9 H6 L11,5 V19 L6,15 H2 Z M16,9 L22,15 M16,15 L22,9"),
        ["Calc"] = Icon("M6,2 H18 Q20,2 20,4 V20 Q20,22 18,22 H6 Q4,22 4,20 V4 Q4,2 6,2 M8,6 H16 V9 H8 Z M8,13 H8.3 M12,13 H12.3 M16,13 H16.3 M8,17 H8.3 M12,17 H12.3 M16,17 H16.3"),
        ["Note"] = Icon("M5,3 H19 Q21,3 21,5 V14 L14,21 H5 Q3,21 3,19 V5 Q3,3 5,3 M14,21 V14 H21 M7,8 H16 M7,12 H11"),
        ["Globe"] = Icon("M2,12 A10,10 0 1 1 22,12 A10,10 0 1 1 2,12 M2,12 H22 M12,2 C6,7 6,17 12,22 C18,17 18,7 12,2"),
        ["Settings"] = Icon("M3,7 H7 M13,7 H21 M3,17 H12 M18,17 H21 M7,7 A3,3 0 1 1 13,7 A3,3 0 1 1 7,7 M12,17 A3,3 0 1 1 18,17 A3,3 0 1 1 12,17"),
        ["Mic"] = Icon("M9,5 A3,3 0 0 1 15,5 V12 A3,3 0 0 1 9,12 Z M5,11 A7,7 0 0 0 19,11 M12,18 V22"),
        ["Lock"] = Icon("M6,10 H18 Q20,10 20,12 V19 Q20,21 18,21 H6 Q4,21 4,19 V12 Q4,10 6,10 M7,10 V7 A5,5 0 0 1 17,7 V10 M12,14 V17"),
        ["Search"] = Icon("M2,10 A8,8 0 1 1 18,10 A8,8 0 1 1 2,10 M16,16 L22,22"),
        ["Open"] = Icon("M4,20 L20,4 M6,4 H20 V18"),
        ["Copy"] = Icon("M8,8 H21 V21 H8 Z M4,16 H3 V3 H16 V4"),
        ["Pin"] = Icon("M8,3 H16 L15,5 V11 L18,15 H6 L9,11 V5 Z M12,15 V21"),
        ["AppTile"] = Icon("M3,3 H10 V10 H3 Z M14,3 H21 V10 H14 Z M3,14 H10 V21 H3 Z M14,14 H21 V21 H14 Z")
    };

    static Geometry Icon(string data)
    {
        var shape = Geometry.Parse(data);
        shape.Freeze();
        return shape;
    }

    public static Geometry For(string key) => glyphs.GetValueOrDefault(key, glyphs["AppTile"]);
}
