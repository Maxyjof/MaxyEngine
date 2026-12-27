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
    internal Maxy.Presentation.SurfaceCanvas Desk { get; } = new();
    internal bool Press(Vector2 uv, IPlaySession? session, double wheel = 0) => Desk.Press(renderer, uv, camera, session, wheel);
    private Matrix4x4 camera;
    internal Matrix4x4 PresentedCamera => camera;
#if MAXY_NETWORK
    private NetworkSession? network;
    private static readonly Typeface TagFont = new("Microsoft YaHei UI", FontStyle.Normal, FontWeight.Bold);
    private static readonly IBrush LocalTag = Brush.Parse("#F0156580");
    private static readonly IBrush RemoteTag = Brush.Parse("#E61B253A");
#endif
#if MAXY_WEB
    public Document? DebugScene { get; set; }
#endif
    public string Adapter => renderer.Adapter;
    public int ScreenHistoryLength => renderer.ScreenHistoryLength;
    public int MotionObjectCount => renderer.MotionObjectCount;
    public int MovingObjectCount => renderer.MovingObjectCount;
    public bool SupportsRayQuery => renderer.SupportsRayQuery;
    public bool ReflectionsActive => renderer.ReflectionsActive;
    public bool UsingHardwareRayTracing => renderer.UsingHardwareRayTracing;
    public int RayInstanceCount => renderer.RayInstanceCount;
    public int RayBlasCount => renderer.RayBlasCount;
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

    public bool Present(GameProject project, IPlaySession play, float seconds, Maxy.Presentation.GameCanvas ui)
    {
        if (Bounds.Width < 2 || Bounds.Height < 2) return false;
        Desk.Update(renderer, Playback.VisualState(project.Scene, play).Game, project.Root);
        double scale = Math.Min(TopLevel.GetTopLevel(this)?.RenderScaling ?? 1,
            Math.Min(settings.MaxRenderWidth / Bounds.Width, settings.MaxRenderHeight / Bounds.Height));
        var size = new PixelSize(Math.Max(2, (int)Math.Round(Bounds.Width * scale)),
            Math.Max(2, (int)Math.Round(Bounds.Height * scale)));
        if (bitmap?.PixelSize != size)
        {
            bitmap?.Dispose();
            bitmap = new WriteableBitmap(size, new(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        }

        const float distance = 19;
        float aspect = size.Width / (float)size.Height;
        renderer.GiFocus = Vector3.Zero;
        var scene = project.Scene;
#if MAXY_WEB
        scene = DebugScene ?? scene;
#endif
        var matrix = GameCamera.Projection(project.Module, scene, play, aspect);
        ui.ProjectMarkers(project.Module, scene, play, matrix);
#if MAXY_NETWORK
        network = play as NetworkSession;
        var mesh = network?.Build() ?? Playback.Build(project.Module, scene, play, seconds);
#else
        var mesh = Playback.Build(project.Module, scene, play, seconds);
#endif
        using (var frame = bitmap!.Lock())
            renderer.Draw(CollectionsMarshal.AsSpan(mesh), MotionMesh.Ranges(mesh), matrix, distance, false, size.Width, size.Height, frame.Address, frame.RowBytes);
        camera = matrix;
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
#if MAXY_NETWORK
        if (network == null) return;
        foreach (var player in network.Players)
        {
            var clip = Vector4.Transform(new Vector4(player.Position.X, 1.25f, player.Position.Y, 1), camera);
            if (clip.W <= 0) continue;
            bool owner = network.IsOwner(player.Id);
            string value = $"{(owner ? "我 " : "")}P{player.Number}  ·  {player.Score}";
            var label = new FormattedText(value, System.Globalization.CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, TagFont, 12, Brushes.White);
            double x = (1 + clip.X / clip.W) * Bounds.Width * .5 - label.Width * .5;
            double y = (1 - clip.Y / clip.W) * Bounds.Height * .5 - label.Height;
            context.DrawRectangle(owner ? LocalTag : RemoteTag, null,
                new Rect(x - 5, y - 2, label.Width + 10, label.Height + 4), 4, 4);
            context.DrawText(label, new Point(x,y));
        }
#endif
    }

    public void Dispose()
    {
        bitmap?.Dispose();
        renderer.Dispose();
    }
}
