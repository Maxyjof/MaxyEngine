using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Maxy.Studio;

// Output pixels and editor magnification are independent. Changing zoom never reallocates the render target.
internal readonly record struct GameFormat(int Width, int Height, bool Fixed = false)
{
    internal string Title => Fixed ? $"{Width}×{Height}" : Width == 0 ? "自由比例" : $"{Width} : {Height}";
    internal PixelSize Resolve(Size panel, double density)
    {
        if (Fixed) return new(Width, Height);
        double w = Math.Max(2, panel.Width * density);
        double h = Math.Max(2, panel.Height * density);
        double fit = Math.Min(1, Math.Min(1920 / w, 1200 / h));
        w *= fit; h *= fit;
        if (Width == 0) return new((int)Math.Max(2, Math.Round(w)), (int)Math.Max(2, Math.Round(h)));
        int factor = Math.Max(1, (int)Math.Floor(Math.Min(w / Width, h / Height)));
        return new(Width * factor, Height * factor);
    }
}

sealed partial class Viewport
{
    GameFormat gameFormat;
    double magnification;
    Point? panOrigin;
    Vector pan;
    internal Action<double>? GameZoom;
    double Density => TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
    internal PixelSize GameRenderSize => gameFormat.Resolve(Bounds.Size, Density);
    float GameAspect
    {
        get { var size = GameRenderSize; return (float)size.Width / size.Height; }
    }

    internal double GameScale
    {
        get
        {
            if (magnification > 0) return magnification;
            var size = GameRenderSize;
            return Density * Math.Min(Bounds.Width / size.Width, Bounds.Height / size.Height);
        }
    }

    internal void SetOutput(GameFormat format, double zoom, Point? cursor = null)
    {
        var old = GameScale;
        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        if (format != gameFormat || zoom == 0) pan = default;
        else if (old > 0 && zoom > 0)
        {
            var anchor = (cursor ?? center) - center;
            pan = anchor - (anchor - pan) * (zoom / old);
        }
        gameFormat = format;
        magnification = zoom;
        InvalidateVisual();
    }

    internal void BindGameInput(Action<double> zoom)
    {
        GameZoom = zoom;
        PointerWheelChanged += (_, e) =>
        {
            if (!GameTab || e.Delta.Y == 0) return;
            var next = Math.Clamp(GameScale * Math.Pow(1.15, e.Delta.Y), .05, 10);
            SetOutput(gameFormat, next, e.GetPosition(this));
            GameZoom(next);
            e.Handled = true;
        };
        PointerPressed += (_, e) =>
        {
            if (!GameTab || !e.GetCurrentPoint(this).Properties.IsMiddleButtonPressed) return;
            panOrigin = e.GetPosition(this);
            e.Pointer.Capture(this);
            e.Handled = true;
        };
        PointerMoved += (_, e) =>
        {
            if (!GameTab || panOrigin is not { } lastPoint || e.Pointer.Captured != this) return;
            var current = e.GetPosition(this);
            pan += current - lastPoint;
            panOrigin = current;
            InvalidateVisual();
        };
        PointerReleased += (_, e) =>
        {
            if (panOrigin == null || e.InitialPressMouseButton != MouseButton.Middle) return;
            panOrigin = null;
            e.Pointer.Capture(null);
        };
        PointerCaptureLost += (_, _) => panOrigin = null;
    }

    void DrawGameImage(DrawingContext c, WriteableBitmap image)
    {
        c.DrawRectangle(Brushes.Black, null, new Rect(Bounds.Size));
        var target = GameImageBounds(image.PixelSize);
        if (target.Width > 0 && target.Height > 0) c.DrawImage(image, target);
    }

    internal Rect GameImageBounds(PixelSize size)
    {
        double scale = GameScale / Density;
        double w = size.Width * scale, h = size.Height * scale;
        double dx = (Bounds.Width - w) / 2, dy = (Bounds.Height - h) / 2;
        double limitX = Math.Max(0, -dx), limitY = Math.Max(0, -dy);
        pan = new(Math.Clamp(pan.X, -limitX, limitX), Math.Clamp(pan.Y, -limitY, limitY));
        return new Rect(dx + pan.X, dy + pan.Y, w, h);
    }
}
