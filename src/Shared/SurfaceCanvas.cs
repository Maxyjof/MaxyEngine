using System.Numerics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Maxy.Rendering;
using Maxy.Runtime;

namespace Maxy.Presentation;

// Keep offscreen trees attached for inherited fonts and templates. Only Vulkan presents them.
internal sealed class SurfaceCanvas : Canvas
{
    sealed class Layer
    {
        internal readonly GameCanvas Canvas = new() { EditMode = true };
        internal UiSurface Pose;
        internal GameUI.Root? Root;
        internal int Revision, Upload;
        internal byte[] Pixels = [];
        internal bool Dirty;

        internal bool Update(IUiSurfaceSource source, string path)
        {
            var next = source.Surface;
            var content = source.SurfaceUI;
            int version = source.SurfaceRevision;
            if (!Dirty && Root == content && Revision == version && Pose.Pixels == next.Pixels)
            {
                if (Pose == next) return false;
            }
            else
            {
                int w = (int)next.Pixels.X, h = (int)next.Pixels.Y;
                if (w is < 1 or > 4096 || h is < 1 or > 4096 || next.Pixels != new Vector2(w,h))
                    throw new ArgumentException("三维 UI 的宽高需为 1 到 4096 之间的整数。");
                Canvas.ProjectRoot = path;
                Canvas.Width = w;
                Canvas.Height = h;
                Canvas.Bind(content);
                Canvas.Refresh();
                Canvas.Measure(new Size(w,h));
                Canvas.Arrange(new Rect(0,0,w,h));
                using var bitmap = new RenderTargetBitmap(new(w,h), new(96,96));
                bitmap.Render(Canvas);
                if (Pixels.Length != w*h*4) Pixels = new byte[w*h*4];
                var handle = GCHandle.Alloc(Pixels, GCHandleType.Pinned);
                try { bitmap.CopyPixels(new PixelRect(0,0,w,h), handle.AddrOfPinnedObject(), Pixels.Length, w*4); }
                finally { handle.Free(); }
                Root = content;
                Revision = version;
                Upload++;
                Dirty = false;
            }
            Pose = next;
            return true;
        }
    }

    readonly List<Layer> layers = [];
    readonly Renderer.UiLayer[] batch = new Renderer.UiLayer[Renderer.MaxUiSurfaces];
    sealed record Drag(Layer Layer, GameUI.Slider Slider, double Start, double Length, double Grab);
    Drag? drag;
    IPointer? pointer;
    public bool Dragging => drag != null;

    public SurfaceCanvas()
    {
        Width = Height = 0;
        ClipToBounds = true;
        IsHitTestVisible = false;
    }

    internal Vector2 ProjectCenter(string id, Matrix4x4 camera)
    {
        foreach (var layer in layers)
            if (layer.Canvas.ElementBounds(id) is Rect rect &&
                WorldUI.TryProject(layer.Pose.Point(new Vector2((float)rect.Center.X, (float)rect.Center.Y) / layer.Pose.Pixels), camera, out var uv))
                return uv;
        throw new InvalidOperationException($"Cannot project surface control {id}");
    }

    static IUiSurfaceSource? Source(IPlaySession? session, int index)
    {
        if (session is IUiSurfaceGroup group)
            return index < group.Surfaces.Count ? group.Surfaces[index] : null;
        return index == 0 ? session as IUiSurfaceSource : null;
    }

    public bool Update(Renderer renderer, IPlaySession? session, string path)
    {
        int count = session is IUiSurfaceGroup group ? group.Surfaces.Count : session is IUiSurfaceSource ? 1 : 0;
        if (count > batch.Length) throw new ArgumentException($"三维 UI 最多支持 {batch.Length} 个面板。");
        bool changed = count != layers.Count;
        while (layers.Count > count)
        {
            var old = layers[^1];
            if (drag?.Layer == old) EndDrag();
            old.Canvas.Bind(null);
            Children.Remove(old.Canvas);
            layers.RemoveAt(layers.Count - 1);
            batch[layers.Count] = default;
        }
        for (int i = 0; i < count; i++)
        {
            if (layers.Count == i)
            {
                layers.Add(new());
                Children.Add(layers[i].Canvas);
            }
            var layer = layers[i];
            var source = Source(session, i)!;
            if (drag?.Layer == layer && (layer.Root != source.SurfaceUI || layer.Pose.Pixels != source.Surface.Pixels))
                EndDrag();
            if (!layer.Update(source, path)) continue;
            var pose = layer.Pose;
            batch[i] = new(pose.World, pose.Size, (int)pose.Pixels.X, (int)pose.Pixels.Y,
                pose.DoubleSided, layer.Pixels, layer.Upload);
            changed = true;
        }
        if (drag is { } active && active.Layer.Canvas.ViewFor(active.Slider) is not { IsEffectivelyEnabled: true, IsEffectivelyVisible: true }) EndDrag();
        if (changed) renderer.SetUiSurfaces(batch.AsSpan(0, count));
        return changed;
    }

    public bool Press(Renderer renderer, Vector2 uv, Matrix4x4 camera, IPlaySession? session, double wheel = 0)
    {
        if (session is not (IUiSurfaceSource or IUiSurfaceGroup))
            return wheel == 0 && session is IUiSurfaceInput handler && handler.PressSurface(uv, camera);
        int index = renderer.UiSurfaceAt(uv);
        if ((uint)index >= layers.Count || Source(session, index) is not { } source) return false;
        var layer = layers[index];
        var canvas = layer.Canvas;
        if (layer.Root != source.SurfaceUI || layer.Revision != source.SurfaceRevision ||
            !layer.Pose.TryPick(uv, camera, out var hit) ||
            canvas.HitElement(new Point(hit.Pixels.X, hit.Pixels.Y)) is not { Enabled: true } element ||
            canvas.ViewFor(element) is not { IsEffectivelyEnabled: true } view) return false;
        if (wheel != 0)
        {
            var scroll = view as ScrollViewer ?? view.FindAncestorOfType<ScrollViewer>();
            if (scroll == null) return false;
            scroll.Offset = new Avalonia.Vector(0, scroll.Offset.Y - wheel * 42);
            layer.Dirty = true;
            return true;
        }
        switch (element)
        {
            case GameUI.Button button:
                button.Clicked();
                break;
            case GameUI.Toggle toggle:
                toggle.Value = !toggle.Value;
                toggle.Changed?.Invoke(toggle.Value);
                break;
            case GameUI.Slider slider:
                var track = view.GetVisualDescendants().OfType<Track>().FirstOrDefault();
                if (track?.Thumb is not { } thumb || track.TranslatePoint(default, canvas) is not Point start) return false;
                double radius = thumb.Bounds.Width / 2, length = track.Bounds.Width - radius * 2;
                if (!(length > 0)) return false;
                double center = start.X + radius + length * (slider.Value - slider.Min) / (slider.Max - slider.Min);
                double delta = hit.Pixels.X - center;
                var next = new Drag(layer, slider, start.X + radius, length, Math.Abs(delta) <= radius ? delta : 0);
                SetValue(next, hit.Pixels.X);
                drag = next;
                break;
            default: return false;
        }
        layer.Dirty = true;
        return true;
    }

    static void SetValue(Drag active, double x)
    {
        var slider = active.Slider;
        var before = slider.Value;
        slider.Value = slider.Min + Math.Clamp((x - active.Start - active.Grab) / active.Length, 0, 1) * (slider.Max - slider.Min);
        if (before == slider.Value) return;
        active.Layer.Dirty = true;
        slider.Changed?.Invoke(slider.Value);
    }

    // Continue on the infinite local plane after leaving the track. Only the initial press tests coverage.
    internal void MoveDrag(Vector2 uv, Matrix4x4 camera)
    {
        if (drag is not { } active) return;
        var pose = active.Layer.Pose;
        if (!active.Slider.Enabled || !active.Slider.Visible ||
            active.Layer.Canvas.ViewFor(active.Slider) is not { IsEffectivelyEnabled: true, IsEffectivelyVisible: true })
        { EndDrag(); return; }
        if (!UiSurface.TryRay(Vector2.Clamp(uv, Vector2.Zero, Vector2.One), camera, out var origin, out var direction) ||
            !Matrix4x4.Invert(pose.World, out var inverse)) return;
        var start = Vector3.Transform(origin, inverse);
        var delta = Vector3.TransformNormal(direction, inverse);
        if (delta.Z == 0) return;
        float distance = -start.Z / delta.Z;
        float x = (.5f + (start.X + delta.X * distance) / pose.Size.X) * pose.Pixels.X;
        if (distance >= 0 && float.IsFinite(x)) SetValue(active, x);
    }

    internal void EndDrag()
    {
        drag = null;
        var old = pointer;
        pointer = null;
        old?.Capture(null);
    }

    internal void CaptureSlider(IPointer input, Control host)
    {
        if (!Dragging) return;
        pointer = input;
        input.Capture(host);
    }

    internal void Connect(Control host, Func<Rect> bounds, Func<Matrix4x4> camera, Func<bool> ready, Action<Exception> error)
    {
        host.PointerMoved += (_, e) =>
        {
            if (pointer != e.Pointer) return;
            e.Handled = true;
            var rect = bounds();
            if (!ready() || !e.GetCurrentPoint(host).Properties.IsLeftButtonPressed || rect.Width <= 0 || rect.Height <= 0)
            { EndDrag(); return; }
            var p = e.GetPosition(host);
            try { MoveDrag(new((float)((p.X-rect.X)/rect.Width), (float)((p.Y-rect.Y)/rect.Height)), camera()); }
            catch (Exception ex) { EndDrag(); error(ex); }
        };
        host.PointerReleased += (_, e) =>
        {
            if (pointer != e.Pointer || e.InitialPressMouseButton != MouseButton.Left) return;
            e.Handled = true;
            EndDrag();
        };
        host.PointerCaptureLost += (_, e) => { if (pointer == e.Pointer) { pointer = null; drag = null; } };
        host.DetachedFromVisualTree += (_, _) => EndDrag();
    }
}
