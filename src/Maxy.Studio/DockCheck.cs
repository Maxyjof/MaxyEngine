using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace Maxy.Studio;

sealed partial class DockWorkspace
{
    internal async Task VerifyDocking(Action<string> screenshot)
    {
        static void Check(bool valid, string message)
        {
            if (!valid) throw new InvalidOperationException("Dock check: " + message);
        }
        var original = JsonSerializer.Serialize(state);
        try
        {
            Check(Dual, "expected dual layout");
            var rect = groups[0];
            Point p = rect.TranslatePoint(new Point(rect.Bounds.Width * .5, rect.Bounds.Height * .5), this)!.Value;
            var join = At(2, p);
            Check(join.Kind == Kind.Join && join.Other == 0, "center target");
            using var pointer = new Pointer(87, PointerType.Mouse, true);
            var grip = groups[2].GetVisualDescendants().OfType<Border>().Single(c => Equals(c.Tag, "DockGrip.2"));
            var start = grip.TranslatePoint(new Rect(grip.Bounds.Size).Center, owner)!.Value;
            var destination = this.TranslatePoint(p, owner)!.Value;
            var left = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
            grip.RaiseEvent(new PointerPressedEventArgs(grip, pointer, owner, start, 0, left, KeyModifiers.None, 1));
            grip.RaiseEvent(new PointerEventArgs(PointerMovedEvent, grip, pointer, owner, destination, 0, left, KeyModifiers.None));
            Check(target.IsVisible, "preview");
            await Task.Delay(130);
            screenshot("dock-preview");
            grip.RaiseEvent(new PointerReleasedEventArgs(grip, pointer, owner, destination, 0, new(), KeyModifiers.None, MouseButton.Left));
            await Task.Delay(170);
            Check(Dual && groups[0] == groups[2] && tools[2].IsEffectivelyVisible && tools[0].Parent == null, "group");
            ShowPane(0);
            await Task.Delay(170);
            Check(tools[0].IsEffectivelyVisible && tools[2].Parent == null, "activate tab");
            screenshot("dock-tabs");
            Move(2, new(Kind.After, Edge.Right, 1));
            await Task.Delay(170);
            Check(Dual && Slots(Edge.Right).Count() == 2 && tools[1].IsEffectivelyVisible && tools[2].IsEffectivelyVisible, "split");
            screenshot("dock-split");
            ToggleMaximize(2);
            await Task.Delay(150);
            Check(Maximized == 2 && tools[2].Bounds.Width >= Bounds.Width - 5, "maximize");
            screenshot("dock-maximized");
            RestoreMaximized();
            await Task.Delay(100);
            Check(Maximized == -1 && groups[2].Parent == wells[1], "restore");
            Move(2, new(Kind.Float));
            await Task.Delay(150);
            Check(windows[2]?.IsVisible == true && Dual, "float");
            windows[2]!.Close();
            await Task.Delay(150);
            Check(windows[2] == null && !state.Panes[2].Floating && groups[2].Parent == wells[1], "return");
            Remember();
            state = JsonSerializer.Deserialize<Layout>(JsonSerializer.Serialize(state))!;
            Apply();
            Check(Slots(Edge.Right).Count() == 2 && Dual, "round trip");
        }
        finally
        {
            target.IsVisible = false;
            RestoreMaximized();
            ReleaseWindow(2);
            state = JsonSerializer.Deserialize<Layout>(original)!;
            Apply();
            await Task.Delay(200);
        }
    }
}
