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
}
