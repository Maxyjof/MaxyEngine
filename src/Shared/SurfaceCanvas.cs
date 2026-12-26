using System.Numerics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Maxy.Rendering;
using Maxy.Runtime;

namespace Maxy.Presentation;

// Keep the offscreen tree attached for inherited fonts and templates. Only Vulkan presents it.
internal sealed class SurfaceCanvas : Canvas
{
    readonly GameCanvas canvas = new() { EditMode = true };
    UiSurface pose;
    GameUI.Root? root;
    int revision;
    byte[] pixels = [];

    public SurfaceCanvas()
    {
        Width = Height = 0;
        ClipToBounds = true;
        IsHitTestVisible = false;
        Children.Add(canvas);
    }

    internal Vector2 ProjectCenter(string id, Matrix4x4 camera)
    {
        if (canvas.ElementBounds(id) is Rect rect &&
            WorldUI.TryProject(pose.Point(new Vector2((float)rect.Center.X, (float)rect.Center.Y) / pose.Pixels), camera, out var uv))
            return uv;
        throw new InvalidOperationException($"Cannot project surface control {id}");
    }

    public bool Update(Renderer renderer, IPlaySession? session, string path)
    {
        if (session is not IUiSurfaceSource source)
        {
            if (root == null) return false;
            canvas.Bind(null);
            root = null;
            pixels = [];
            renderer.ClearUiSurface();
            return true;
        }
        var next = source.Surface;
        var content = source.SurfaceUI;
        int version = source.SurfaceRevision;
        if (root == content && revision == version && pose.Pixels == next.Pixels)
        {
            if (pose == next) return false;
            renderer.SetUiSurfacePose(next.World, next.Size, next.DoubleSided);
        }
        else
        {
            int w = (int)next.Pixels.X, h = (int)next.Pixels.Y;
            if (w is < 1 or > 4096 || h is < 1 or > 4096 || next.Pixels != new Vector2(w,h))
                throw new ArgumentException("三维 UI 的宽高需为 1 到 4096 之间的整数。");
            canvas.ProjectRoot = path;
            canvas.Width = w;
            canvas.Height = h;
            canvas.Bind(content);
            canvas.Refresh();
            canvas.Measure(new Size(w,h));
            canvas.Arrange(new Rect(0,0,w,h));
            using var bitmap = new RenderTargetBitmap(new(w,h), new(96,96));
            bitmap.Render(canvas);
            if (pixels.Length != w*h*4) pixels = new byte[w*h*4];
            var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
            try { bitmap.CopyPixels(new PixelRect(0,0,w,h), handle.AddrOfPinnedObject(), pixels.Length, w*4); }
            finally { handle.Free(); }
            renderer.SetUiSurface(next.World, next.Size, pixels, w,h, next.DoubleSided);
            root = content;
            revision = version;
        }
        pose = next;
        return true;
    }

    public bool Press(Renderer renderer, Vector2 uv, Matrix4x4 camera, IPlaySession? session)
    {
        if (session is not IUiSurfaceSource source)
            return session is IUiSurfaceInput handler && handler.PressSurface(uv, camera);
        if (root == source.SurfaceUI && revision == source.SurfaceRevision && renderer.UiVisibleAt(uv) &&
            pose.TryPick(uv, camera, out var hit) &&
            canvas.HitElement(new Point(hit.Pixels.X, hit.Pixels.Y)) is GameUI.Button { Enabled: true } button &&
            canvas.EnabledInTree(button))
        {
            button.Clicked();
            return true;
        }
        return false;
    }
}
