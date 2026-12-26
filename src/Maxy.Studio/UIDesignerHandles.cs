using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Maxy.Runtime;
using UI = Maxy.Runtime.GameUI;

namespace Maxy.Studio;

sealed partial class Studio
{
    sealed partial class LayoutEditor
    {
        readonly Canvas handles = new();
        readonly Border horizontalGuide = Guide(), verticalGuide = Guide();
        readonly List<(Border Grip, int X, int Y)> grips = [];

        static Border Guide() => new() { Background = Ink("FFAE60"), IsHitTestVisible = false, IsVisible = false };

        sealed record Manipulation(UiNode Panel, Rect Box, Point Start, IPointer Pointer, int X, int Y)
        {
            public UiNode Next = Panel;
            public readonly List<double> Vertical = [], Horizontal = [];
        }

        double CanvasScale
        {
            get
            {
                var origin = canvas.TranslatePoint(default, Window);
                var unit = canvas.TranslatePoint(new Point(1, 0), Window);
                return Math.Clamp((unit?.X - origin?.X) ?? 1, .1, 10);
            }
        }

        void BuildHandles()
        {
            stage.Children.Add(verticalGuide);
            stage.Children.Add(horizontalGuide);
            verticalGuide.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
            horizontalGuide.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top;
            stage.Children.Add(handles);
            for (int y = -1; y <= 1; y++)
            for (int x = -1; x <= 1; x++)
            {
                if (x == 0 && y == 0) continue;
                var cursor = x == 0 ? StandardCursorType.SizeNorthSouth : y == 0 ? StandardCursorType.SizeWestEast :
                    x == y ? StandardCursorType.TopLeftCorner : StandardCursorType.TopRightCorner;
                var grip = new Border
                {
                    Background = Ink("DEF6FF"), BorderBrush = Ink("1871A8"),
                    Cursor = new Cursor(cursor)
                };
                grips.Add((grip, x, y));
                handles.Children.Add(grip);
                int dx = x, dy = y;
                grip.PointerPressed += (_, e) =>
                {
                    if (interactive || drag != null || !e.GetCurrentPoint(canvas).Properties.IsLeftButtonPressed ||
                        Current() is not { } item || canvas.ElementBounds(item.Panel.Id) is not { } box) return;
                    canvas.Focus();
                    StartManipulation(item.Panel, box, e.GetPosition(canvas), e.Pointer, dx, dy);
                    e.Pointer.Capture(canvas);
                    e.Handled = true;
                };
            }
        }

        void PositionHandles(Rect box)
        {
            handles.IsVisible = selected != null && Array.Exists(document.Panels, p => p.Id == selected);
            if (!handles.IsVisible) return;
            double pixel = 1 / CanvasScale;
            foreach (var (grip, x, y) in grips)
            {
                grip.Width = grip.Height = 9 * pixel;
                grip.BorderThickness = new Thickness(pixel);
                Canvas.SetLeft(grip, box.Center.X + x * box.Width / 2 - grip.Width / 2);
                Canvas.SetTop(grip, box.Center.Y + y * box.Height / 2 - grip.Height / 2);
            }
        }

        void StartManipulation(UiNode panel, Rect box, Point point, IPointer pointer, int x, int y)
        {
            var d = drag = new Manipulation(panel, box, point, pointer, x, y);
            foreach (double f in new[] { 0, .05, .5, .95, 1 })
            {
                d.Vertical.Add(f * stage.Width);
                d.Horizontal.Add(f * stage.Height);
            }
            foreach (var other in document.Panels)
                if (other.Id != panel.Id && canvas.ElementBounds(other.Id) is { } b)
                {
                    d.Vertical.AddRange([b.Left, b.Center.X, b.Right]);
                    d.Horizontal.AddRange([b.Top, b.Center.Y, b.Bottom]);
                }
        }

        // Offset is measured at the anchor. For a centred panel, growing one side
        // moves the centre by half the growth; the opposite side stays in place.
        static (double Position, double? Size, double? Guide) AdjustAxis(
            double offset, double? size, double start, double extent, int side, double anchor, double delta,
            List<double> guides, double tolerance, bool grid)
        {
            if (Math.Abs(delta) < .5) return (offset, size, null);
            var shift = Math.Round(delta);
            double? guide = null;
            if (grid)
            {
                double value = side == 0 ? offset : start + (side > 0 ? extent : 0);
                shift = Math.Round((value + shift) / 8) * 8 - value;
            }
            else if (tolerance > 0)
            {
                double correction = 0;
                foreach (var line in guides)
                for (int edge = -1; edge <= 1; edge++)
                {
                    if (side != 0 && edge != side) continue;
                    double diff = line - (start + extent * (1 + edge) / 2 + shift);
                    if (Math.Abs(diff) >= tolerance) continue;
                    tolerance = Math.Abs(diff);
                    correction = diff;
                    guide = line;
                }
                shift += correction;
            }
            if (side != 0)
            {
                double length = Math.Clamp(extent + side * shift, Math.Min(12, extent), 32768);
                if (length != extent + side * shift) guide = null;
                shift = (length - extent) * (side < 0 ? anchor - 1 : anchor);
                if (length != extent) size = length;
            }
            return (Math.Clamp(offset + shift, -32768, 32768), size, guide);
        }

        void UpdateManipulation(Manipulation d, UI.Panel panel, Point pointer, KeyModifiers mods)
        {
            var delta = pointer - d.Start;
            bool resizing = d.X != 0 || d.Y != 0;
            bool grid = mods.HasFlag(KeyModifiers.Shift);
            double scale = CanvasScale;
            double tolerance = !guides.IsVisible || mods.HasFlag(KeyModifiers.Alt) ? 0 : 5 / scale;
            var anchor = panel.WorldTarget == null ? panel.Anchor : UI.Anchor.BottomCenter;
            var hx = anchor switch
            {
                UI.Anchor.TopLeft or UI.Anchor.CenterLeft or UI.Anchor.BottomLeft => 0,
                UI.Anchor.TopRight or UI.Anchor.CenterRight or UI.Anchor.BottomRight => 1,
                _ => .5
            };
            var vy = anchor switch
            {
                UI.Anchor.TopLeft or UI.Anchor.TopCenter or UI.Anchor.TopRight => 0,
                UI.Anchor.BottomLeft or UI.Anchor.BottomCenter or UI.Anchor.BottomRight => 1,
                _ => .5
            };
            var a = AdjustAxis(d.Panel.X, d.Panel.Width, d.Box.X, d.Box.Width, d.X, hx,
                resizing && d.X == 0 ? 0 : delta.X, d.Vertical, tolerance, grid);
            var b = AdjustAxis(d.Panel.Y, d.Panel.Height, d.Box.Y, d.Box.Height, d.Y, vy,
                resizing && d.Y == 0 ? 0 : delta.Y, d.Horizontal, tolerance, grid);
            verticalGuide.IsVisible = a.Guide != null;
            horizontalGuide.IsVisible = b.Guide != null;
            verticalGuide.Width = horizontalGuide.Height = 1 / scale;
            verticalGuide.Margin = new(a.Guide ?? 0, 0, 0, 0);
            horizontalGuide.Margin = new(0, b.Guide ?? 0, 0, 0);
            d.Next = d.Panel with { X = a.Position, Y = b.Position, Width = a.Size, Height = b.Size };
            panel.X = a.Position;
            panel.Y = b.Position;
            if (resizing && canvas.ControlFor(d.Panel.Id) is { } view)
            {
                view.Width = a.Size ?? double.NaN;
                view.Height = b.Size ?? double.NaN;
            }
            canvas.Refresh();
            Locate();
            Notify($"{d.Panel.Name}    X {panel.X:0.#}    Y {panel.Y:0.#}    {a.Size ?? d.Box.Width:0.#} × {b.Size ?? d.Box.Height:0.#}    ·    Esc 取消");
        }

        async Task VerifyHandles()
        {
            if (!handles.IsVisible || grips.Count != 8) throw new Exception("Missing resize grips");
            foreach (var anchor in new[] { 0d, .5, 1 })
            foreach (int side in new[] { -1, 1 })
            {
                var result = AdjustAxis(0, null, 10, 80, side, anchor, 12, [], 0, false);
                var left = result.Position - (result.Size!.Value - 80) * anchor;
                if (left != (side == -1 ? 12 : 0) || result.Size != 80 + side * 12)
                    throw new Exception("Resize anchor drift");
            }
            if (AdjustAxis(0, null, 10, 80, 0, .5, 9, [100], 5, false).Position != 10)
                throw new Exception("Smart positioning");
            var before = document;
            var box = canvas.ElementBounds("settings")!.Value;
            using var pointer = new Pointer(74, PointerType.Mouse, true);
            var held = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
            var start = canvas.TranslatePoint(box.BottomRight, Window)!.Value;
            var end = canvas.TranslatePoint(box.BottomRight + new Point(32, 24), Window)!.Value;
            var grip = grips.Single(g => g.X == 1 && g.Y == 1).Grip;
            grip.RaiseEvent(new PointerPressedEventArgs(grip, pointer, Window, start, 0, held, KeyModifiers.Alt, 1));
            canvas.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, canvas, pointer, Window, end, 0, held, KeyModifiers.Alt));
            canvas.RaiseEvent(new PointerReleasedEventArgs(canvas, pointer, Window, end, 0, new(), KeyModifiers.Alt, MouseButton.Left));
            if (document.Panels.Last().Width != box.Width + 32 || document.Panels.Last().Height != box.Height + 24)
                throw new Exception("Scaled resize gesture failed");
            History(undo, redo);
            if (!ReferenceEquals(document, before)) throw new Exception("Resize undo failed");
            await Task.Delay(200);
        }
    }
}
