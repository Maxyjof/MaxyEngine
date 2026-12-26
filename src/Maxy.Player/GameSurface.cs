using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Maxy.Rendering;
using Maxy.Runtime;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Maxy.Player;

sealed class GameSurface(BuildSettings settings) : Control, IDisposable
{
    private readonly Renderer renderer = new() { Lighting = settings.Lighting };
    private WriteableBitmap? bitmap;
    public string Adapter => renderer.Adapter;
    public int ScreenHistoryLength => renderer.ScreenHistoryLength;
    public bool SupportsRayQuery => renderer.SupportsRayQuery;
    public bool ReflectionsActive => renderer.ReflectionsActive;
    public bool UsingHardwareRayTracing => renderer.UsingHardwareRayTracing;
    public bool SupportsVirtualGeometry => renderer.SupportsVirtualGeometry;
    public bool GeometryPending => renderer.GeometryPending;
    public GeometryStats Geometry => renderer.Geometry;
    public ulong VulkanAllocatedBytes => renderer.AllocatedBytes;
    public int SourceTriangles { get; private set; }
    public long PageUploads { get; private set; }
    public long PageMisses { get; private set; }
    public long PageEvictions { get; private set; }
    public long NearProbeWrites { get; private set; }
    public long FarProbeWrites { get; private set; }
    public PixelSize TargetSize => bitmap?.PixelSize ?? default;

    public bool Present(GameProject project, IPlaySession play, float seconds)
    {
        if (Bounds.Width < 2 || Bounds.Height < 2) return false;
        double scale = Math.Min(TopLevel.GetTopLevel(this)?.RenderScaling ?? 1,
            Math.Min(settings.MaxRenderWidth / Bounds.Width, settings.MaxRenderHeight / Bounds.Height));
        var size = new PixelSize(Math.Max(2, (int)Math.Round(Bounds.Width * scale)),
            Math.Max(2, (int)Math.Round(Bounds.Height * scale)));
        if (bitmap?.PixelSize != size)
        {
            bitmap?.Dispose();
            bitmap = new WriteableBitmap(size, new(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        }

        const float yaw = .13f, pitch = 1.02f, distance = 19;
        float aspect = size.Width / (float)size.Height;
        var direction = new Vector3(MathF.Sin(yaw) * MathF.Cos(pitch), MathF.Sin(pitch), MathF.Cos(yaw) * MathF.Cos(pitch));
        var eye = direction * distance * Math.Max(1, 1.42f / aspect);
        var focus = Vector3.Zero;
        renderer.GiFocus = focus;
        var matrix = Matrix4x4.CreateLookAt(eye, focus, Vector3.UnitY)
            * Matrix4x4.CreatePerspectiveFieldOfView(.77f, aspect, .08f, 300);
        var mesh = Playback.Build(project.Module, project.Scene, play, seconds);
        using (var frame = bitmap!.Lock())
            renderer.Draw(CollectionsMarshal.AsSpan(mesh), matrix, distance, false, size.Width, size.Height, frame.Address, frame.RowBytes);
        SourceTriangles = mesh.Count / 3;
        PageUploads += Geometry.Uploads;
        PageMisses += Geometry.Misses;
        PageEvictions += Geometry.Evictions;
        NearProbeWrites += renderer.LastUpdatedProbes;
        FarProbeWrites += renderer.LastFarUpdatedProbes;
        InvalidateVisual();
        return true;
    }

    public override void Render(DrawingContext context)
    {
        if (bitmap != null) context.DrawImage(bitmap, new Rect(Bounds.Size));
    }

    public void Dispose()
    {
        bitmap?.Dispose();
        renderer.Dispose();
    }
}
