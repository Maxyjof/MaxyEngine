using Avalonia.Automation;
using Avalonia.Controls;
using Maxy.Runtime;

namespace Maxy.Studio;

sealed partial class Studio
{
    const string GameIcon = "M1 2 H19 V15 H1 Z M10 15 V19 M5 19 H15";
    const string ChevronIcon = "M0 0 L4 4 8 0";
    const string GraphIcon = "M1 2 V18 H19 M4 12 L8 8 12 11 18 4";
    const string SceneIcon = "M1 5 L9 1 17 5 9 9 Z M1 9 L9 13 17 9 M1 13 L9 17 17 13";
    const string CodeIcon = "M5 3 L0 8 5 13 M11 3 L16 8 11 13 M10 0 L6 16";
    const string AxesIcon = "M9 10 V1 M6 4 L9 1 12 4 M9 10 L17 15 M17 11 V15 H13 M9 10 L1 15 M1 11 V15 H5";
    const string HomeIcon = "M1 9 L10 1 19 9 M4 7 V18 H8 V12 H12 V18 H16 V7";
    const string RefreshIcon = "M18 3 V9 H12 M18 9 A8 8 0 0 0 3 6 M2 17 V11 H8 M2 11 A8 8 0 0 0 17 14";
    const string HandIcon = "M4 13 L1 9 Q0 6 3 7 L6 10 V4 A1.5 1.5 0 0 1 9 4 V9 M9 4 V2 A1.5 1.5 0 0 1 12 2 V9 M12 4 A1.5 1.5 0 0 1 15 4 V10 M15 7 A1.5 1.5 0 0 1 18 7 V13 Q18 16 15 19 H9 Z";
    const string GearIcon = "M8 1 H12 L13 4 16 3 19 7 17 10 19 13 16 17 13 16 12 19 H8 L7 16 4 17 1 13 3 10 1 7 4 3 7 4 Z M7 10 A3 3 0 1 0 13 10 A3 3 0 1 0 7 10";
    const string GemIcon = "M1 7 L5 2 H15 L19 7 10 18 Z M1 7 H19 M10 18 L6 7 10 2 14 7 Z";
    const string StackIcon = "M6 1 H14 V9 H6 Z M1 10 H9 V18 H1 Z M11 10 H19 V18 H11 Z";
    const string PictureIcon = "M1 2 H19 V18 H1 Z M1 15 L7 9 11 13 14 10 19 15 M12 6 A2 2 0 1 0 16 6 A2 2 0 1 0 12 6";

    static void Describe(Control control, string text)
    {
        ToolTip.SetTip(control, text);
        AutomationProperties.SetName(control, text);
    }

    // Only the editor knows these small-size silhouettes. Other project kinds keep a neutral object icon.
    static Control ObjectGlyph(Prefab prefab)
    {
        var path = prefab.Kind switch
        {
            "Sphere" => "M1 10 A9 9 0 1 0 19 10 A9 9 0 1 0 1 10 M4 10 Q5 5 10 4",
            "Cylinder" => "M2 5 C2 0 18 0 18 5 C18 10 2 10 2 5 V15 C2 20 18 20 18 15 V5",
            "Cone" => "M10 1 L2 16 C2 20 18 20 18 16 Z M2 16 Q10 12 18 16",
            "Torus" => "M1 10 A9 9 0 1 0 19 10 A9 9 0 1 0 1 10 M6 10 A4 4 0 1 0 14 10 A4 4 0 1 0 6 10",
            "Visitor" or "Player" => "M6 5 A4 4 0 1 0 14 5 A4 4 0 1 0 6 5 M2 19 Q2 12 10 12 Q18 12 18 19 Z",
            "Plinth" => "M1 8 L10 4 19 8 10 12 Z M1 8 V12 L10 16 19 12 V8 M10 12 V16",
            "Arch" => "M1 19 V10 A9 9 0 0 1 19 10 V19 H15 V10 A5 5 0 0 0 5 10 V19 Z",
            "Print" => PictureIcon,
            "Bench" => "M3 2 H17 V8 H3 Z M5 8 V11 M15 8 V11 M1 11 H19 V14 H1 Z M4 14 V18 M16 14 V18",
            "Driver" => "M1 14 V7 H7 V2 H12 L14 8 V14 H1 M7 7 H14 M16 1 V15 H20 M3 17 H6 M10 17 H13",
            "Amber" => "M1 6 H9 V14 H1 Z M11 6 H19 V14 H11 Z",
            "Cyan" => StackIcon,
            "Violet" => "M1 1 H9 V9 H1 Z M11 1 H19 V9 H11 Z M1 11 H9 V19 H1 Z M11 11 H19 V19 H11 Z",
            "Gem" => GemIcon,
            "Wall" => "M3 1 H17 V5 H3 Z M5 5 V15 M15 5 V15 M10 5 V15 M3 15 H17 V19 H3 Z",
            "Pine" => "M10 0 L4 8 H7 L1 15 H19 L13 8 H16 Z M10 15 V20",
            "Rock" => "M1 14 L5 5 13 2 19 10 17 16 H4 Z M5 5 L12 9 19 10 M12 9 L9 16",
            "Goal" => "M2 19 V9 A8 8 0 0 1 18 9 V19 M5 12 H15 M10 7 L15 12 10 17",
            _ => Cube
        };
        var color = prefab.Tint is { Length: 6 } tint && tint.All(Uri.IsHexDigit) && tint != "9FAFFD" ? tint : "D0D5DA";
        var rgb = Ink(color).Color;
        // Keep saturated dark project colors visible against the hierarchy background.
        if (rgb.R * 0.213 + rgb.G * 0.715 + rgb.B * 0.072 < 147)
            color = $"{(rgb.R * 2 + 255) / 3:X2}{(rgb.G * 2 + 255) / 3:X2}{(rgb.B * 2 + 255) / 3:X2}";
        var icon = VectorIcon(path, color, 14);
        Describe(icon, prefab.Title);
        return icon;
    }
}
