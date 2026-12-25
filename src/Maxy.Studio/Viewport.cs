using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using CubeRun;
using System.Numerics;
using Maxy.Rendering;
using System.Runtime.InteropServices;
using Avalonia.Input;
using static System.MathF;

namespace Maxy.Studio;

sealed class Viewport : Control, IDisposable
{
    readonly Renderer renderer = new();
    readonly Island island = new();
    WriteableBitmap? bitmap;
    public string Adapter => renderer.Adapter;
    public Scene Scene = null!;
    public Run? Game;
    public int Selected;
    public double Time;
    public bool GridVisible;
    public Action<int>? Select;
    public Action<Item, bool>? Move;
    public string Tool = "移动";
    public float Yaw = .42f, Pitch = .63f, Distance = 17.7f;
    public Vector3 Target = new(0, .35f, 0);
    public void Reset() { Target = new(0, .35f, 0); Pitch = .63f; Yaw = .42f; Distance = 17.7f; }
    public void FrameSelection()
    {
        var item = Scene.Items[Selected]; Target = new(item.X, item.Y + .8f, item.Z); Distance = 7;
    }
    public void PlayCamera() { Yaw = .13f; Pitch = 1.02f; Distance = 19; Target = default; }
    Matrix4x4 Matrix
    {
        get
        {
            float ratio = (float)(Bounds.Width / Math.Max(Bounds.Height, 1));
            Vector3 eye = Target + new Vector3(Sin(Yaw) * Cos(Pitch), Sin(Pitch), Cos(Yaw) * Cos(Pitch)) * Distance * Math.Max(1f, 1.42f / Math.Max(.1f, ratio));
            return Matrix4x4.CreateLookAt(eye, Target, Vector3.UnitY) * Matrix4x4.CreatePerspectiveFieldOfView(.77f, Math.Max(.1f, ratio), .08f, 120);
        }
    }
    Point Screen(Vector3 v)
    {
        var clip = Vector4.Transform(new Vector4(v, 1), Matrix);
        return new((1 + clip.X / clip.W) * Bounds.Width / 2, (1 - clip.Y / clip.W) * Bounds.Height / 2);
    }
    Vector3 Ground(Point point, float height = 0)
    {
        Matrix4x4.Invert(Matrix, out var inv);
        Vector3 Unproject(float depth)
        {
            var v = Vector4.Transform(new Vector4((float)(point.X / Bounds.Width * 2 - 1), (float)(1 - point.Y / Bounds.Height * 2), depth, 1), inv);
            return new Vector3(v.X, v.Y, v.Z) / v.W;
        }
        var a = Unproject(0); var dir = Unproject(1) - a;
        if (Math.Abs(dir.Y) < .001f) return Target;
        return a + dir * ((height - a.Y) / dir.Y);
    }
    static Vector3 Center(Item item) => new(item.X, item.Y + item.Scale * (item.Kind switch
    {
        "Pine" => 1.25f,
        "Goal" => 1.1f,
        "Wall" => .9f,
        "Gem" => 1,
        "Cube" => .5f,
        _ => .38f
    }), item.Z);
    static double Gap(Point a, Point b) => double.Hypot(a.X - b.X, a.Y - b.Y);
    double HandleSize => Distance * .105;
    Point Tip(Item a, int axis) => Screen(Center(a) + Axes[axis] * (float)HandleSize);
    static readonly Vector3[] Axes = [Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ];
    Item? initial;
    int mode, axis;
    Point last, origin;
    public Viewport()
    {
        ClipToBounds = true;
        PointerWheelChanged += (_, e) => { if (Game != null) return; Distance = Math.Clamp(Distance * Pow(.9f, (float)e.Delta.Y), 3, 40); e.Handled = true; };
        PointerPressed += (_, e) =>
        {
            Focus();
            var p = e.GetPosition(this);
            last = origin = p;
            var props = e.GetCurrentPoint(this).Properties;
            if (Game != null) return;
            mode = props.IsRightButtonPressed ? 2 : props.IsMiddleButtonPressed ? 3 : 1;
            if (mode == 1)
            {
                if (Game != null) { mode = 0; return; }
                axis = -1;
                var selected = Scene.Items[Selected];
                for (int i = 0; i < 3; i++) if (Gap(p, Tip(selected, i)) < 13) axis = i;
                if (axis < 0)
                {
                    int hit = -1; double best = double.MaxValue;
                    for (int i = 0; i < Scene.Items.Length; i++)
                    {
                        var a = Scene.Items[i]; var c = Center(a);
                        var half = Gap(Screen(c), Screen(c + Vector3.UnitY * a.Scale));
                        var d = Gap(p, Screen(c));
                        if (d < Math.Max(12, half * (a.Kind is "Goal" or "Pine" or "Wall" ? 1.2 : .83)) && d < best) { best = d; hit = i; }
                    }
                    if (hit < 0) { mode = 0; return; }
                    Select?.Invoke(hit);
                }
                initial = Scene.Items[Selected];
            }
            e.Pointer.Capture(this);
        };
        PointerMoved += (_, e) =>
        {
            var p = e.GetPosition(this); var dx = (float)(p.X - last.X); var dy = (float)(p.Y - last.Y);
            if (mode == 2) { Yaw -= dx * .008f; Pitch = Math.Clamp(Pitch + dy * .007f, .12f, 1.54f); }
            if (mode == 3) Target += Ground(last) - Ground(p);
            last = p;
            if (mode != 1 || initial is not { } a || Game != null || Gap(origin, p) < 2) return;
            var delta = Ground(p, Center(a).Y) - Ground(origin, Center(a).Y);
            float x = (float)(p.X - origin.X), y = (float)(p.Y - origin.Y);
            if (axis >= 0)
            {
                var tip = Tip(a, axis); var c = Screen(Center(a));
                var u = (float)(tip.X - c.X); var v = (float)(tip.Y - c.Y);
                delta = Axes[axis] * (float)HandleSize * (x * u + y * v) / Math.Max(u * u + v * v, 1);
            }
            bool decoration = a.Kind is "Pine" or "Rock" or "Cube";
            float Snap(float v) => e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? Round(v * 4) / 4 : Round(v, 2);
            var next = Tool switch
            {
                "旋转" => a with { Yaw = Round((a.Yaw + x) % 360) },
                "缩放" when a.Kind != "Player" => a with { Scale = Math.Clamp(Round(a.Scale + (x - y) * .007f, 2), .5f, 2) },
                "移动" => a with
                {
                    X = Math.Clamp(Snap(a.X + delta.X), -6.4f, 6.4f),
                    Z = Math.Clamp(Snap(a.Z + delta.Z), -4.4f, 4.4f),
                    Y = decoration ? Math.Clamp(Snap(a.Y + delta.Y), 0, 4) : 0
                },
                _ => a
            };
            Move?.Invoke(next, false);
        };
        void Finish()
        {
            if (mode == 1 && Game == null && initial != null) Move?.Invoke(Scene.Items[Selected], true);
            mode = 0; initial = null;
        }
        PointerReleased += (_, e) => { Finish(); e.Pointer.Capture(null); };
        PointerCaptureLost += (_, _) => Finish();
    }

    public override void Render(DrawingContext c)
    {
        if (Bounds.Width < 1 || Bounds.Height < 1) return;
        var scale = Math.Min(1.55, 1900 / Bounds.Width);
        var size = new PixelSize((int)Math.Max(2, Bounds.Width * scale), (int)Math.Max(2, Bounds.Height * scale));
        if (bitmap?.PixelSize != size)
        {
            bitmap?.Dispose();
            bitmap = new WriteableBitmap(size, new(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        }
        var mesh = island.Build(Scene, Game, (float)Time);
        using (var frame = bitmap!.Lock())
            renderer.Draw(CollectionsMarshal.AsSpan(mesh), Matrix, Distance, GridVisible && Game == null, size.Width, size.Height, frame.Address, frame.RowBytes);
        c.DrawImage(bitmap, new Rect(Bounds.Size));
        if (Game != null) return;
        var compass = new Point(Bounds.Width - 57, 56);
        c.DrawEllipse(Brush.Parse("#77242839"), null, compass, 43, 43);
        var colors = new[] { "#FF6865", "#60EC90", "#5498FF" };
        for (int i = 0; i < 3; i++)
        {
            var projected = Screen(Target + Axes[i]);
            double k = Distance * .77 / Bounds.Height * 28;
            var tip = new Point(compass.X + (projected.X - Bounds.Width / 2) * k, compass.Y + (projected.Y - Bounds.Height / 2) * k);
            var brush = Brush.Parse(colors[i]);
            c.DrawLine(new Pen(brush, 2), compass, tip);
            c.DrawEllipse(brush, null, tip, 8, 8);
            var label = new FormattedText("XYZ"[i].ToString(), System.Globalization.CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, new Typeface("Segoe UI", FontStyle.Normal, FontWeight.Bold), 10, Brushes.Black);
            c.DrawText(label, new Point(tip.X - label.Width / 2, tip.Y - label.Height / 2));
        }
        var obj = Scene.Items[Selected];
        var center = Screen(Center(obj));
        if (!new Rect(Bounds.Size).Contains(center)) return;

        var ring = new Pen(Brushes.White, 1.5);
        for (int i = 0; i < 3; i++)
        {
            var brush = Brush.Parse(colors[i]);
            var p = Tip(obj, i);
            var dx = (p.X - center.X) / Math.Max(1, Gap(p, center)); var dy = (p.Y - center.Y) / Math.Max(1, Gap(p, center));
            c.DrawLine(new Pen(Brush.Parse("#55243541"), 5), center, p);
            c.DrawLine(new Pen(brush, 3), center, p);
            if (Tool == "移动")
            {
                var geom = new StreamGeometry();
                using (var g = geom.Open())
                {
                    g.BeginFigure(new(p.X + dx * 6, p.Y + dy * 6), true);
                    g.LineTo(new(p.X - dx * 8 - dy * 5, p.Y - dy * 8 + dx * 5));
                    g.LineTo(new(p.X - dx * 8 + dy * 5, p.Y - dy * 8 - dx * 5)); g.EndFigure(true);
                }
                c.DrawGeometry(brush, null, geom);
            }
            else c.DrawEllipse(brush, ring, p, 5, 5);
        }
        c.DrawEllipse(Brushes.White, new Pen(Brushes.Black, 1), center, 5, 5);
        if (Tool == "旋转") c.DrawEllipse(null, ring, center, 47, 47);
    }
    public WriteableBitmap Preview(string kind)
    {
        var model = new Island(true);
        var item = new Item("Preview", kind, 0, 0);
        var mesh = model.Build(new(5, [item]), null, 1);
        var center = Center(item);
        float extent = kind switch { "Pine" => 3.45f, "Wall" => 2.7f, "Rock" => 2.1f, "Gem" => 2.05f, "Goal" => 3.2f, "Cube" => 1.95f, _ => 1.5f };
        var camera = Matrix4x4.CreateLookAt(center + new Vector3(3, 2.4f, 5), center, Vector3.UnitY) * Matrix4x4.CreateOrthographic(extent, extent, .1f, 20);
        var bmp = new WriteableBitmap(new(144, 144), new(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using var buffer = bmp.Lock();
        renderer.Draw(CollectionsMarshal.AsSpan(mesh), camera, -10, false, 144, 144, buffer.Address, buffer.RowBytes);
        return bmp;
    }
    public void Dispose() { bitmap?.Dispose(); renderer.Dispose(); }
}
