using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Maxy.Rendering;
using Maxy.Runtime;
using static System.MathF;

namespace Maxy.Studio;

sealed partial class Studio
{
    internal bool GamePaused => paused;
}

sealed partial class Viewport : Control, IDisposable
{
    readonly Renderer renderer = new();
    LightingSettings projectLighting = new();
    public LightingSettings Lighting
    {
        get => projectLighting;
        set
        {
            if (projectLighting == value) return;
            projectLighting = value;
            // A lighting-only edit changes the pixels even when time, scene and camera are stationary.
            drawn = null;
            InvalidateVisual();
        }
    }
    IGameModule module;
    public bool SamePreview(IGameModule next, string kind)
    {
        if (!prefabGeometry.TryGetValue(kind, out var previous) ||
            !prefabs.TryGetValue(kind, out var prefab) || !next.Prefabs.Contains(prefab)) return false;
        var current = next.Build(new Document([new Node(kind, kind)]), null, 0, true);
        return previous.AsSpan().SequenceEqual(CollectionsMarshal.AsSpan(current));
    }

    public void ReplaceModule(IGameModule next)
    {
        var definitions = next.Prefabs.ToDictionary(p => p.Kind);
        foreach (var key in prefabGeometry.Keys.ToArray())
            if (!SamePreview(next, key)) prefabGeometry.Remove(key);
        module = next;
        prefabs = definitions;
        ClearGeometry();
        InvalidateVisual();
    }
    Dictionary<string, Prefab> prefabs;
    readonly Dictionary<string, Vertex[]> prefabGeometry = [];
    WriteableBitmap? bitmap;
    Document? drawn;
    StaticMesh? editMesh;
    Matrix4x4 drawnCamera;
    bool drawnGrid, drawnGame, drawnTab;
    double drawnTime;
    public void ReleaseSession() => ClearGeometry();
    public double FrameMilliseconds { get; private set; }
    public double MeshMilliseconds { get; private set; }
    public double? GpuMilliseconds => renderer.GpuMilliseconds;
    internal bool AutoGrid = true;
    internal float GridUnit = 1;
    internal float GridSpacing
    {
        get
        {
            if (!AutoGrid) return GridUnit;
            float ratio = (float)(Bounds.Width / Math.Max(1, Bounds.Height));
            float height = SceneNavigation.EyeDistance(Distance, ratio) * 2 * Tan(VerticalFov * PI / 360);
            // Keep each interval near 36 logical pixels, with familiar 1/2/5 steps.
            float target = height * 36 / (float)Math.Max(1, Bounds.Height);
            float decade = Pow(10, Floor(Log10(Max(.001f, target))));
            float factor = target / decade;
            return Math.Clamp(decade * (factor < 1.414f ? 1 : factor < 3.162f ? 2 : factor < 7.071f ? 5 : 10), .001f, 1000);
        }
    }
    public long RenderedFrames { get; private set; }
    public int UpdatedProbes { get; private set; }
    public int VoxelBytes { get; private set; }
    public int TriangleCount { get; private set; }
    public int PixelWidth => bitmap?.PixelSize.Width ?? 0;
    public int PixelHeight => bitmap?.PixelSize.Height ?? 0;
    public bool Cached { get; private set; }
    private int settleFrames;
    public int ScreenHistoryLength => renderer.ScreenHistoryLength;
    public bool SupportsVirtualGeometry => renderer.SupportsVirtualGeometry;
    public bool GeometryPending { get; private set; }
    public GeometryStats Geometry { get; private set; }
    public int SubmittedTriangles => Geometry.Active ? Geometry.Triangles : TriangleCount;
    public void RefineFrame()
    {
        if (settleFrames > 0 || GeometryPending) InvalidateVisual();
    }
    public string Adapter => renderer.Adapter;
    public bool SupportsRealtimeGI => renderer.SupportsRealtimeGI;
    public bool SupportsRayQuery => renderer.SupportsRayQuery;
    public bool ReflectionsActive { get; private set; }
    public bool UsingHardwareRayTracing { get; private set; }
    public int RayInstanceCount { get; private set; }
    public int RayBlasCount { get; private set; }
    bool initialView = true;
    public Document Scene
    {
        get;
        set
        {
            field = value;
            if (!initialView) return;
            initialView = false;
            if (module is IGameCamera camera)
            {
                Orthographic = camera.TopDownEditor(value);
                if (Orthographic || camera.EditorOrbit(value) != null) Reset();
            }
        }
    } = new([]);
    public IPlaySession? Game;
    public bool GameTab
    {
        get;
        set { if (field != value) CancelNavigation(); field = value; }
    }
    public int Selected = -1;
    public HashSet<int> Selection = [];
    public double Time;
    public bool GridVisible;
    public bool Gizmos = true;
    public bool Orthographic;
    readonly Point[] compassTips = new Point[3];
    public Action<int[], bool>? SelectMany;
    internal Action<int, Vector3?>? SceneContext;
    long contextStart;
    public Action<Node[], bool>? Move;
    public string Tool = "移动";
    public float Yaw = .42f, Pitch = .63f, Distance = 18.6f;
    public Vector3 Target = new(0, .35f, 0);
    public void Reset()
    {
        if (Orthographic && module is IGameCamera camera && camera.TopDownEditor(Scene))
        {
            Target = Vector3.Zero; Pitch = 1.569f; Yaw = 0; Distance = 6 / Tan(VerticalFov * PI / 360);
        }
        else if (module is IGameCamera custom && custom.EditorOrbit(Scene) is { } orbit &&
            float.IsFinite(orbit.Target.X + orbit.Target.Y + orbit.Target.Z + orbit.Yaw + orbit.Pitch + orbit.Distance) &&
            Abs(orbit.Pitch) < PI / 2 && orbit.Distance > 0)
        {
            (Target, Yaw, Pitch, Distance) = orbit;
        }
        else
        {
            Target = new(0, .35f, 0); Pitch = .63f; Yaw = .42f; Distance = 18.6f;
        }
        InvalidateVisual();
    }
    public void PlayCamera() { GameTab = true; InvalidateVisual(); }
    bool Valid(int i) => (uint)i < (uint)Scene.Items.Length;
    Prefab Metadata(Node n) => prefabs.TryGetValue(n.Kind, out var p) ? p : new(n.Kind, n.Kind, .5f, 2);
    static readonly Vector3[] Axes = [Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ];
    static readonly IBrush[] Colors = [Brush.Parse("#FF6865"), Brush.Parse("#60EC90"), Brush.Parse("#5498FF")];
    static readonly Pen[] AxisPens = Colors.Select(c => new Pen(c, 2.8)).ToArray();
    static readonly Pen[] RotationPens = Colors.Select(c => new Pen(c, 2)).ToArray();
    static readonly Pen White = new(Brushes.White, 1.3);
    static readonly Pen Shadow = new(Brush.Parse("#63243541"), 5);
    static readonly Pen SelectionPen = new(Brush.Parse("#FFD469"), 1.6);
    static readonly IBrush SelectionFill = Brush.Parse("#334784FF");
    static readonly IBrush CompassFill = Brush.Parse("#77242839");
    static readonly FormattedText[] AxisLabels = "XYZ".Select(c => new FormattedText(c.ToString(),
        System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
        new Typeface("Segoe UI", FontStyle.Normal, FontWeight.Bold), 10, Brushes.Black)).ToArray();

    Vector3 Center(Document doc, Node item) => Vector3.Transform(new Vector3(0, Metadata(item).Height, 0), doc.Matrix(item));
    Vector3 Center(Node item)
    {
        int i = Array.FindIndex(Scene.Items, other => other.Id == item.Id);
        return i < 0 ? Center(Scene, item) : SceneCenter(i);
    }
    public void FrameSelection()
    {
        if (!Valid(Selected)) return;
        var bounds = Selection.Where(Valid).Append(Selected).Select(SceneCenter).Where(p => float.IsFinite(p.X)).ToArray();
        if (bounds.Length == 0) return;
        var min = bounds.Aggregate(Vector3.Min);
        var max = bounds.Aggregate(Vector3.Max);
        Target = (min + max) * .5f;
        var item = Scene.Items[Selected];
        Distance = Math.Clamp((max - min).Length() * 1.6f + Metadata(item).Extent * item.Scale * 2.2f, 4, 75);
        InvalidateVisual();
    }

    internal void ProjectMarkers(Maxy.Presentation.GameCanvas canvas)
    {
        if (canvas.HasMarkers) canvas.ProjectMarkers(module, Scene, Game, GameProjection(GameAspect));
    }

    Matrix4x4 Camera
    {
        get
        {
            if (GameTab) return GameProjection(GameAspect);
            float ratio = (float)(Bounds.Width / Math.Max(Bounds.Height, 1));
            Vector3 eye = Target + SceneNavigation.Back(Yaw, Pitch) * SceneNavigation.EyeDistance(Distance, ratio);
            var fov = VerticalFov * (PI / 180);
            var height = Vector3.Distance(eye, Target) * 2 * Tan(fov / 2);
            var projection = Orthographic ? Matrix4x4.CreateOrthographic(height * Math.Max(.1f, ratio), height, NearClip, FarClip) : Matrix4x4.CreatePerspectiveFieldOfView(fov, Math.Max(.1f, ratio), NearClip, FarClip);
            return Matrix4x4.CreateLookAt(eye, Target, Vector3.UnitY) * projection;
        }
    }
    Point Screen(Vector3 v)
    {
        var clip = Vector4.Transform(new Vector4(v, 1), Camera);
        if (!float.IsFinite(clip.X) || !float.IsFinite(clip.Y) || !float.IsFinite(clip.W) || clip.W <= 0 || clip.Z < 0 || clip.Z > clip.W) return new(-100000, -100000);
        return new((1 + clip.X / clip.W) * Bounds.Width / 2, (1 - clip.Y / clip.W) * Bounds.Height / 2);
    }
    (Vector3 origin, Vector3 dir) Ray(Point p)
    {
        Matrix4x4.Invert(Camera, out var inv);
        Vector3 Unproject(float z)
        {
            var v = Vector4.Transform(new Vector4((float)(p.X / Bounds.Width * 2 - 1), (float)(1 - p.Y / Bounds.Height * 2), z, 1), inv);
            return new Vector3(v.X, v.Y, v.Z) / v.W;
        }
        var a = Unproject(0);
        return (a, Vector3.Normalize(Unproject(.5f) - a));
    }

    Vertex[] PreviewGeometry(string kind)
    {
        if (prefabGeometry.TryGetValue(kind, out var vertices)) return vertices;
        return prefabGeometry[kind] = module.Build(new Document([new Node(kind, kind)]), null, 0, true).ToArray();
    }

    // Two-sided Möller–Trumbore. Keep the direction unnormalized after the inverse
    // transform so t stays comparable between nonuniformly scaled objects.
    static float TriangleHit(Vector3 origin, Vector3 ray, Vector3 a, Vector3 b, Vector3 c)
    {
        var ab = b - a; var ac = c - a;
        var normal = Vector3.Cross(ray, ac);
        var det = Vector3.Dot(ab, normal);
        if (Abs(det) < 1e-8f) return float.PositiveInfinity;
        var v = origin - a;
        float s = Vector3.Dot(v, normal) / det;
        if (s < 0 || s > 1) return float.PositiveInfinity;
        var cross = Vector3.Cross(v, ab);
        float u = Vector3.Dot(ray, cross) / det;
        if (u < 0 || s + u > 1) return float.PositiveInfinity;
        var t = Vector3.Dot(ac, cross) / det;
        return t > 0 ? t : float.PositiveInfinity;
    }

    int Pick(Point p)
    {
        var (start, dir) = Ray(p);
        var camera = Camera;
        float best = float.PositiveInfinity;
        int hit = -1;
        for (int i = 0; i < Scene.Items.Length; i++)
        {
            var mesh = WorldVertices(i);
            for (int k = 0; k + 2 < mesh.Length; k += 3)
            {
                float t = TriangleHit(start, dir, mesh[k].Position, mesh[k+1].Position, mesh[k+2].Position);
                if (t >= best) continue;
                var clip = Vector4.Transform(new Vector4(start + dir * t, 1), camera);
                if (clip.W > 0 && clip.Z >= 0 && clip.Z <= clip.W) { best = t; hit = i; }
            }
        }
        return hit;
    }

    Vector3 Ground(Point point, float height)
    {
        var (a, dir) = Ray(point);
        if (Abs(dir.Y) < .02f) return Target;
        return a + dir * Math.Clamp((height - a.Y) / dir.Y, -150, 150);
    }
    static double Gap(Point a, Point b) => double.Hypot(a.X - b.X, a.Y - b.Y);
    static double Segment(Point p, Point a, Point b)
    {
        var dx = b.X - a.X; var dy = b.Y - a.Y;
        double s = Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / Math.Max(.01, dx * dx + dy * dy), 0, 1);
        return Gap(p, new(a.X + dx * s, a.Y + dy * s));
    }
    float Radius(Vector3 center) => Math.Clamp((Orthographic ? EyeDistance : Vector4.Transform(new Vector4(center, 1), Camera).W) * 144 * Tan(VerticalFov * PI / 360) / (float)Bounds.Height, .03f, 30f);
    Vector3 Axis(Document doc, Node n, int axis)
    {
        if (Tool == "移动") return Axes[axis];
        return Vector3.Normalize(Vector3.TransformNormal(Axes[axis], doc.Matrix(n)));
    }
    bool Allow(Node n, int i)
    {
        var def = Metadata(n);
        return Tool switch
        {
            "旋转" => !def.Grounded || i == 1,
            "缩放" => !def.FixedSize,
            _ => !def.Grounded || i != 1
        };
    }
    int Handles(Node n, Point pointer, DrawingContext? draw)
    {
        Vector3 center = Center(n);
        var c = Screen(center);
        var radius = Radius(center);
        var closest = 8.5; int axis = -1;
        for (int i = 0; i < 3; i++)
        {
            if (!Allow(n, i)) continue;
            if (Tool == "旋转")
            {
                var u = Axis(Scene, n, (i + 1) % 3) * radius;
                var v = Axis(Scene, n, (i + 2) % 3) * radius;
                var prev = Screen(center + u);
                for (int s = 1; s <= 48; s++)
                {
                    var a = Tau * s / 48;
                    var next = Screen(center + u * Cos(a) + v * Sin(a));
                    draw?.DrawLine(RotationPens[i], prev, next);
                    var d = Segment(pointer, prev, next);
                    if (d < closest) { closest = d; axis = i; }
                    prev = next;
                }
                continue;
            }
            var tip = Screen(center + Axis(Scene, n, i) * radius);
            var length = Math.Max(Gap(tip, c), 1);
            var dx = (tip.X - c.X) / length; var dy = (tip.Y - c.Y) / length;
            var distance = Segment(pointer, new(c.X + dx * 12, c.Y + dy * 12), tip);
            if (distance < closest && Gap(c, pointer) > 9) { closest = distance; axis = i; }
            if (draw == null) continue;
            draw.DrawLine(Shadow, c, tip); draw.DrawLine(AxisPens[i], c, tip);
            if (Tool == "移动")
            {
                var geom = new StreamGeometry();
                using (var g = geom.Open())
                {
                    g.BeginFigure(new(tip.X + dx * 6, tip.Y + dy * 6), true);
                    g.LineTo(new(tip.X - dx * 8 - dy * 5, tip.Y - dy * 8 + dx * 5));
                    g.LineTo(new(tip.X - dx * 8 + dy * 5, tip.Y - dy * 8 - dx * 5)); g.EndFigure(true);
                }
                draw.DrawGeometry(Colors[i], null, geom);
            }
            else draw.DrawRectangle(Colors[i], White, new Rect(tip.X - 4, tip.Y - 4, 9, 9));
        }
        draw?.DrawEllipse(Brushes.White, new Pen(Brushes.Black, 1), c, 5, 5);
        return axis;
    }

    internal Maxy.Presentation.SurfaceCanvas Desk { get; } = new();
    internal void UpdateSurface(string path)
    {
        if (Desk.Dragging && (Game?.Result != null || TopLevel.GetTopLevel(this) is Studio { GamePaused: true })) Desk.EndDrag();
        if (!Desk.Update(renderer, GameTab && Game != null ? Playback.VisualState(Scene, Game).Game : null, path)) return;
        displayDirty = true;
        InvalidateVisual();
    }

    internal bool PressSurface(Point point, double wheel = 0)
    {
        if (!GameTab || !drawnTab || !drawnGame || Game is not { Result: null } ||
            TopLevel.GetTopLevel(this) is Studio { GamePaused: true }) return false;
        var rect = GameImageBounds(GameRenderSize);
        if (!rect.Contains(point) || rect.Width <= 0 || rect.Height <= 0) return false;
        var uv = new Vector2((float)((point.X - rect.X) / rect.Width), (float)((point.Y - rect.Y) / rect.Height));
        try { return Desk.Press(renderer, uv, drawnCamera, Playback.VisualState(Scene, Game).Game, wheel); }
        catch (Exception e) { System.Diagnostics.Trace.TraceError(e.ToString()); return false; }
    }

    enum Gesture { None, Drag, Orbit, Pan, Marquee, Fly, Zoom, GameLook }

    ILookInput? LookTarget => GameTab && TopLevel.GetTopLevel(this) is not Studio { GamePaused: true }
        ? GameCamera.LookTarget(Scene, Game) : null;
    Gesture gesture;
    IPointer? captured;
    readonly HashSet<Key> flightKeys = [];
    readonly DispatcherTimer flight = new() { Interval = TimeSpan.FromMilliseconds(16) };
    long lastMotion;
    bool boost;
    public float FlySpeed { get; set => field = Math.Clamp(value, .1f, 100); } = 6;
    public float LookSensitivity { get; set => field = Math.Clamp(value, .1f, 5); } = 1;
    public bool InvertLookY { get; set; }
    public bool IsFlying => gesture == Gesture.Fly;
    float EyeDistance => SceneNavigation.EyeDistance(Distance, (float)(Bounds.Width / Math.Max(1, Bounds.Height)));

    public void CancelNavigation()
    {
        Desk.EndDrag();
        ClearSnapHover();
        if (gesture == Gesture.Drag && snapDrag != null) CancelMeshDrag();
        if (gesture is not (Gesture.Fly or Gesture.Orbit or Gesture.Pan or Gesture.Zoom or Gesture.GameLook)) return;
        gesture = Gesture.None;
        StopFlight();
        if (captured?.Captured == this) captured.Capture(null);
        captured = null;
        InvalidateVisual();
    }

    void StopFlight()
    {
        flight.Stop();
        flightKeys.Clear();
        boost = false;
    }

    void FlightKey(KeyEventArgs e, bool down)
    {
        if (gesture != Gesture.Fly) return;
        if (down) contextStart = 0;
        if (down && e.Key == Key.Escape) { CancelNavigation(); e.Handled = true; return; }
        e.Handled = true;
        if (e.Key is not (Key.W or Key.A or Key.S or Key.D or Key.Q or Key.E or Key.LeftShift or Key.RightShift)) return;
        if (down) flightKeys.Add(e.Key); else flightKeys.Remove(e.Key);
        boost = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        if (e.Key is Key.LeftShift or Key.RightShift) InvalidateVisual();
    }

    void Fly()
    {
        if (!IsFocused || GameTab || Orthographic || captured?.Captured != this) { CancelNavigation(); return; }
        long now = Stopwatch.GetTimestamp();
        float dt = (float)Stopwatch.GetElapsedTime(lastMotion, now).TotalSeconds;
        lastMotion = now;
        MoveCamera(dt);
    }

    void MoveCamera(float dt)
    {
        int AxisKey(Key positive, Key negative) => (flightKeys.Contains(positive) ? 1 : 0) - (flightKeys.Contains(negative) ? 1 : 0);
        var offset = SceneNavigation.Motion(Yaw, Pitch, AxisKey(Key.D, Key.A), AxisKey(Key.E, Key.Q),
            AxisKey(Key.W, Key.S), FlySpeed, boost, dt);
        if (offset == Vector3.Zero) return;
        Target += offset;
        InvalidateVisual();
    }
    Point last, origin;
    Vector3 dragPivot;
    int handle, primary;
    int[] affected = [];
    Document? initial;
    bool moved, additive;
    Rect Box => new(Math.Min(origin.X, last.X), Math.Min(origin.Y, last.Y), Math.Abs(last.X - origin.X), Math.Abs(last.Y - origin.Y));

    public Viewport(IGameModule module)
    {
        this.module = module;
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.HighQuality);
        prefabs = module.Prefabs.ToDictionary(p => p.Kind);
        ClipToBounds = Focusable = true;
        flight.Tick += (_, _) => Fly();
        KeyDown += (_, e) => FlightKey(e, true);
        KeyUp += (_, e) => FlightKey(e, false);
        KeyDown += (_, e) => MeshSnapKey(e, true);
        KeyUp += (_, e) => MeshSnapKey(e, false);
        PointerExited += (_, _) => { vertexHint = null; InvalidateVisual(); };
        LostFocus += (_, _) => CancelNavigation();
        DetachedFromVisualTree += (_, _) => CancelNavigation();
        Desk.Connect(this, () => GameImageBounds(GameRenderSize), () => drawnCamera,
            () => GameTab && Game is { Result: null } && TopLevel.GetTopLevel(this) is not Studio { GamePaused: true },
            ex => Trace.TraceError(ex.ToString()));
        PointerWheelChanged += (_, e) =>
        {
            if (GameTab) { if (e.Delta.Y != 0) e.Handled = PressSurface(e.GetPosition(this), e.Delta.Y); return; }
            contextStart = 0;
            if (gesture == Gesture.Fly) FlySpeed *= Pow(1.25f, (float)e.Delta.Y);
            else Distance = Math.Clamp(Distance * Pow(.9f, (float)e.Delta.Y), 1, 75);
            e.Handled = true; InvalidateVisual();
        };
        PointerPressed += (_, e) =>
        {
            Focus();
            contextStart = 0;
            if (gesture != Gesture.None) return;
            origin = last = e.GetPosition(this);
            var props = e.GetCurrentPoint(this).Properties;
            if (GameTab)
            {
                if (Desk.Dragging) return;
                if (props.PointerUpdateKind == PointerUpdateKind.LeftButtonPressed)
                {
                    e.Handled = PressSurface(origin);
                    if (e.Handled) Desk.CaptureSlider(e.Pointer, this);
                    return;
                }
                if (!props.IsRightButtonPressed || LookTarget == null) return;
                gesture = Gesture.GameLook;
                captured = e.Pointer;
                captured.Capture(this);
                e.Handled = true;
                return;
            }
            bool alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);
            if (ShowCompass && !alt && props.IsLeftButtonPressed && origin.X > Bounds.Width - 110 && origin.Y < 110)
            {
                for (int axis = 0; axis < 3; axis++) if (Gap(compassTips[axis], origin) <= 11)
                {
                    Yaw = axis == 0 ? MathF.PI / 2 : 0;
                    Pitch = axis == 1 ? 1.569f : .08f;
                    InvalidateVisual(); return;
                }
            }
            additive = e.KeyModifiers.HasFlag(KeyModifiers.Control);
            handle = -1; moved = false;
            if (alt && props.IsLeftButtonPressed) gesture = additive ? Gesture.Pan : Gesture.Orbit;
            else if (alt && props.IsRightButtonPressed) gesture = Gesture.Zoom;
            else if (props.IsRightButtonPressed)
            {
                if (e.KeyModifiers == KeyModifiers.None) contextStart = Stopwatch.GetTimestamp();
                gesture = Orthographic ? Gesture.Orbit : Gesture.Fly;
            }
            else if (props.IsMiddleButtonPressed || (Tool == "平移" && props.IsLeftButtonPressed)) gesture = Gesture.Pan;
            else if (props.IsLeftButtonPressed)
            {
                var mode = SnapMode(e.KeyModifiers);
                if (mode == MeshMode.None && Gizmos && Valid(Selected)) handle = Handles(Scene.Items[Selected], origin, null);
                var source = mode == MeshMode.Vertex ? SnapSource(origin) : null;
                var hit = mode == MeshMode.Vertex ? source?.Index ?? -1 : handle >= 0 ? Selected : Pick(origin);
                if (mode == MeshMode.Vertex && hit < 0)
                {
                    // A latched tool must still allow changing selection between snaps.
                    int picked = Pick(origin);
                    if (picked >= 0)
                    {
                        SelectMany?.Invoke([picked], additive);
                        return;
                    }
                }
                if (mode != MeshMode.None) additive = false;
                if (hit < 0) gesture = Gesture.Marquee;
                else if (additive && handle < 0) { SelectMany?.Invoke([hit], true); InvalidateVisual(); return; }
                else
                {
                    if (!Selection.Contains(hit) || !Valid(Selected)) SelectMany?.Invoke([hit], false);
                    if (!Valid(Selected)) return;
                    initial = Scene; primary = Selected; dragPivot = Center(Scene.Items[primary]);
                    var indices = Selection.Where(Valid).Append(primary).Distinct().ToArray();
                    var selected = indices.Select(i => Scene.Items[i].Id).ToHashSet();
                    bool HasAncestor(Node n)
                    {
                        while (n.Parent is Guid parent)
                        {
                            if (selected.Contains(parent)) return true;
                            n = Scene.Items.First(a => a.Id == parent);
                        }
                        return false;
                    }
                    affected = indices.Where(i => !HasAncestor(Scene.Items[i])).ToArray();
                    if (mode != MeshMode.None) BeginMeshDrag(mode, source?.Position ?? dragPivot);
                    gesture = Gesture.Drag;
                }
            }
            if (gesture != Gesture.None)
            {
                captured = e.Pointer;
                captured.Capture(this);
                if (gesture == Gesture.Fly)
                {
                    boost = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
                    lastMotion = Stopwatch.GetTimestamp();
                    flight.Start();
                }
                e.Handled = true;
            }
            InvalidateVisual();
        };
        PointerMoved += (_, e) =>
        {
            var p = e.GetPosition(this);
            if (gesture == Gesture.None)
            {
                last = p;
                RefreshSnapHover();
                return;
            }
            if (gesture == Gesture.GameLook)
            {
                if (captured != e.Pointer) return;
                if (!e.GetCurrentPoint(this).Properties.IsRightButtonPressed || LookTarget is not { } input)
                {
                    CancelNavigation();
                    return;
                }
                GameCamera.Drag(input, p.X - last.X, p.Y - last.Y);
                e.Handled = true;
            }
            else if (!GameTab)
            {
                if (gesture is Gesture.Fly or Gesture.Orbit)
                {
                    if (contextStart != 0 && Gap(p, origin) < 4) return;
                    contextStart = 0;
                    SceneNavigation.Look(ref Target, ref Yaw, ref Pitch, gesture == Gesture.Fly ? EyeDistance : 0,
                        (float)(p.X - last.X), (float)(p.Y - last.Y), LookSensitivity, InvertLookY);
                }
                if (gesture == Gesture.Zoom)
                    Distance = Math.Clamp(Distance * Exp((float)(p.Y - last.Y + last.X - p.X) * .008f), 1, 75);
                if (gesture == Gesture.Pan)
                {
                    var right = SceneNavigation.Right(Yaw);
                    var up = Vector3.Cross(SceneNavigation.Back(Yaw, Pitch), right);
                    Target += (right * (float)(last.X - p.X) + up * (float)(p.Y - last.Y)) * EyeDistance * (2 * Tan(VerticalFov * PI / 360)) / Max(1, (float)Bounds.Height);
                }
                if (gesture == Gesture.Drag && initial != null && (moved || Gap(origin, p) > 2))
                {
                    moved = true;
                    if (snapDrag != null) Move?.Invoke(SnapItems(initial, p), false);
                    else Move?.Invoke(TransformItems(initial, p, SnapEnabled ^ e.KeyModifiers.HasFlag(KeyModifiers.Control)), false);
                }
            }
            last = p;
            InvalidateVisual();
        };
        void Finish()
        {
            var old = gesture; gesture = Gesture.None;
            captured = null;
            if (old == Gesture.Fly) StopFlight();
            snapDrag = null;
            if (old == Gesture.Drag && moved && !GameTab) Move?.Invoke(Scene.Items, true);
            if (old == Gesture.Marquee && !GameTab)
            {
                var box = Box;
                var indices = Enumerable.Range(0, Scene.Items.Length).Where(i => box.Contains(Screen(Center(Scene.Items[i])))).ToArray();
                SelectMany?.Invoke(indices, additive);
            }
            initial = null;
            InvalidateVisual();
        }
        PointerReleased += (_, e) =>
        {
            if (e.Pointer != captured) return;
            if (gesture is Gesture.Fly or Gesture.GameLook && e.GetCurrentPoint(this).Properties.IsRightButtonPressed) return;
            var point = e.GetPosition(this);
            bool showContext = !GameTab && contextStart != 0 && e.InitialPressMouseButton == MouseButton.Right &&
                gesture is Gesture.Fly or Gesture.Orbit && e.KeyModifiers == KeyModifiers.None &&
                Gap(origin, point) < 4 && Stopwatch.GetElapsedTime(contextStart).TotalMilliseconds < 400;
            contextStart = 0;
            Finish(); e.Pointer.Capture(null);
            if (showContext && SceneContext != null)
            {
                var (eye, direction) = Ray(point);
                float t = Math.Abs(direction.Y) < .001f ? -1 : -eye.Y / direction.Y;
                Vector3? ground = t >= 0 && t <= Math.Min(150, FarClip) ? eye + direction * t : null;
                e.Handled = true;
                SceneContext(Pick(point), ground);
            }
        };
        PointerCaptureLost += (_, _) =>
        {
            if (snapDrag != null) CancelMeshDrag();
            else Finish();
        };
    }
    Node[] TransformItems(Document start, Point p, bool snap)
    {
        var first = start.Items[primary];
        var pivot = dragPivot;
        var c = Screen(pivot);
        float x = (float)(p.X - origin.X), y = (float)(p.Y - origin.Y);
        var offset = Ground(p, pivot.Y) - Ground(origin, pivot.Y);
        float radius = Radius(pivot);
        float change = (x - y) * .01f;
        if (handle >= 0 && Tool != "旋转")
        {
            var tip = Screen(pivot + Axis(start, first, handle) * radius);
            float dx = (float)(tip.X - c.X), dy = (float)(tip.Y - c.Y);
            change = (x * dx + y * dy) / Max(16, dx * dx + dy * dy);
            offset = Axes[handle] * (radius * change);
        }
        float Quant(float v, float step) => snap && step > 0 ? Round(v / step) * step : v;
        for (int axis = 0; axis < 3; axis++) offset[axis] = Quant(offset[axis], MoveSnap[axis]);
        var items = start.Items.ToArray();
        foreach (var i in affected)
        {
            var n = items[i];
            if (handle >= 0 && !Allow(n, handle)) continue;
            var def = Metadata(n);
            if (Tool == "移动")
            {
                var local = offset;
                if (n.Parent is Guid parent)
                {
                    if (!Matrix4x4.Invert(start.Matrix(start.Items.First(a => a.Id == parent)), out var inv)) continue;
                    local = Vector3.TransformNormal(offset, inv);
                }
                float Coordinate(float old, float d, float max) => Math.Clamp(Abs(d) < .00001f ? old : old + d, -max, max);
                items[i] = n with
                {
                    X = Coordinate(n.X, local.X, def.Grounded ? 6.4f : 200),
                    Y = def.Grounded ? 0 : Coordinate(n.Y, local.Y, 200),
                    Z = Coordinate(n.Z, local.Z, def.Grounded ? 4.4f : 200)
                };
            }
            else if (Tool == "旋转")
            {
                float angle = x;
                if (handle >= 0)
                {
                    var a = Axis(start, first, handle);
                    var (from, d0) = Ray(origin); var (to, d1) = Ray(p);
                    float dot0 = Vector3.Dot(d0, a), dot1 = Vector3.Dot(d1, a);
                    if (Abs(dot0) > .06f && Abs(dot1) > .06f)
                    {
                        var u = from + d0 * (Vector3.Dot(pivot - from, a) / dot0) - pivot;
                        var v = to + d1 * (Vector3.Dot(pivot - to, a) / dot1) - pivot;
                        angle = Atan2(Vector3.Dot(a, Vector3.Cross(u, v)), Vector3.Dot(u, v)) * 180 / PI;
                    }
                    else angle = Abs(x) > Abs(y) ? x : -y;
                }
                float Rot(float degrees) => (degrees + Quant(angle, RotateSnap)) % 360;
                items[i] = handle switch { 0 => n with { Pitch = Rot(n.Pitch) }, 2 => n with { Roll = Rot(n.Roll) }, _ => n with { Yaw = Rot(n.Yaw) } };
            }
            else if (!def.FixedSize)
            {
                var scale = n.Scaling;
                if (LinkScale || handle < 0)
                {
                    var small = Min(scale.X, Min(scale.Y, scale.Z));
                    var large = Max(scale.X, Max(scale.Y, scale.Z));
                    var delta = Quant(change * (handle < 0 ? scale.X : scale[handle]), ScaleSnap);
                    var factor = 1 + delta / (handle < 0 ? scale.X : scale[handle]);
                    scale *= Max(def.MinScale / small, Min(def.MaxScale / large, factor));
                }
                else scale[handle] = Math.Clamp(scale[handle] + Quant(change * scale[handle], ScaleSnap), def.MinScale, def.MaxScale);
                items[i] = n with { Scale = scale.X, ScaleY = scale.Y / scale.X, ScaleZ = scale.Z / scale.X };
            }
        }
        return items;
    }

    public override void Render(DrawingContext c)
    {
        if (Bounds.Width < 1 || Bounds.Height < 1) return;
        var scale = Math.Min(GameTab ? 1 : 2, Math.Min(1920 / Bounds.Width, 1200 / Bounds.Height));
        var size = new PixelSize((int)Math.Max(2, Bounds.Width * scale), (int)Math.Max(2, Bounds.Height * scale));
        if (GameTab) size = GameRenderSize;
        if (bitmap?.PixelSize != size)
        {
            bitmap?.Dispose();
            bitmap = new(size, new(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
            drawn = null;
        }
        var camera = Camera;
        var mode = GameTab ? GeometryView.Shaded : DisplayMode;
        bool inspect = mode != GeometryView.Shaded;
        bool grid = GridVisible && !GameTab && (!inspect || InspectGrid);
        float spacing = grid ? GridSpacing : 1;
        Cached = !displayDirty && renderer.GeometryView == mode && spacing == renderer.GridSpacing && ReferenceEquals(drawn, Scene) && camera == drawnCamera && drawnTab == GameTab && grid == drawnGrid && drawnGame == (Game != null) && (Game == null || drawnTime == Time);
        // Let the temporal filter converge for eight frames after the last camera or scene change.
        if (!Cached) settleFrames = Lighting.Denoise && Lighting.ScreenGI && Lighting.RealtimeGI ? 7 : 0;
        else if (GeometryPending) Cached = false;
        else if (settleFrames > 0) { settleFrames--; Cached = false; }
        if (!Cached)
        {
            displayDirty = false;
            renderer.GeometryView = mode;
            renderer.Lighting = inspect
                ? Lighting with { VirtualGeometry = InspectVirtual, GeometryError = InspectError ?? Lighting.GeometryError,
                    Shadows = false, Reflections = false, RealtimeGI = false }
                : Lighting;
            renderer.GridSpacing = spacing;
            renderer.GiFocus = GameTab ? Vector3.Zero : Target;
            long revision = FrameData.Revision;
            long begin = Stopwatch.GetTimestamp();
            // The editor evaluates an immutable document at time zero. Reuse that snapshot
            // through camera changes and page refinement, independently of thumbnail draws.
            Span<Vertex> mesh = default;
            ReadOnlySpan<ObjectMotion> motion = default;
            if (Game == null && renderer.Lighting.VirtualGeometry)
            {
                if (editMesh == null || !ReferenceEquals(drawn, Scene))
                {
                    var source = module.Build(Scene, null, 0, false);
                    editMesh = new StaticMesh(CollectionsMarshal.AsSpan(source), MotionMesh.Ranges(source));
                }
            }
            else
            {
                editMesh = null;
                if (Game != null)
                {
                    mesh = FrameData.Read(module, Scene, Game, Time);
                    motion = FrameData.Motion;
                }
                else
                {
                    var source = module.Build(Scene, null, 0, false);
                    mesh = CollectionsMarshal.AsSpan(source);
                    motion = MotionMesh.Ranges(source);
                }
            }
            LastRevision = Game == null ? 0 : FrameData.Revision;
            MeshMilliseconds = Game != null && revision == LastRevision ? 0 : Stopwatch.GetElapsedTime(begin).TotalMilliseconds;
            using (var frame = bitmap!.Lock())
            {
                if (editMesh != null)
                    renderer.Draw(editMesh, camera, GameTab ? 19 : Distance, grid, size.Width, size.Height, frame.Address, frame.RowBytes);
                else
                    renderer.Draw(mesh, motion, camera, GameTab ? 19 : Distance, grid, size.Width, size.Height, frame.Address, frame.RowBytes);
            }
            if (renderer.ScreenHistoryLength == 0) settleFrames = 0;
            // Thumbnails share the renderer. Keep statistics from the viewport draw.
            ReflectionsActive = renderer.ReflectionsActive;
            UsingHardwareRayTracing = renderer.UsingHardwareRayTracing;
            RayInstanceCount = renderer.RayInstanceCount;
            RayBlasCount = renderer.RayBlasCount;
            Geometry = renderer.Geometry;
            GeometryPending = renderer.GeometryPending;
            UpdatedProbes = !inspect && Lighting.RealtimeGI && SupportsRealtimeGI ? renderer.LastUpdatedProbes + renderer.LastFarUpdatedProbes : -1;
            VoxelBytes = renderer.LastVoxelBytes + renderer.LastFarVoxelBytes;
            TriangleCount = (editMesh?.VertexCount ?? mesh.Length) / 3; RenderedFrames++;
            FrameMilliseconds = Stopwatch.GetElapsedTime(begin).TotalMilliseconds;
            drawn = Scene; drawnTab = GameTab; drawnCamera = camera; drawnGrid = grid; drawnGame = Game != null; drawnTime = Time;
        }
        if (GameTab) { DrawGameImage(c, bitmap!); return; }
        c.DrawImage(bitmap!, new Rect(Bounds.Size));
        if (ShowOutline) DrawSelectionOutline(c, camera, WorldVertices);
        DrawSceneGizmos(c, camera);
        if (gesture == Gesture.Fly)
        {
            var hint = new FormattedText($"Fly   {FlySpeed * (boost ? 3 : 1):0.##} m/s", System.Globalization.CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, new Typeface("Segoe UI"), 12, Brushes.White);
            c.DrawRectangle(CompassFill, null, new Rect((Bounds.Width - hint.Width) / 2 - 9, 8, hint.Width + 18, hint.Height + 8), 3, 3);
            c.DrawText(hint, new Point((Bounds.Width - hint.Width) / 2, 12));
        }
        if (ShowCompass) DrawCompass(c);
        if (ShowCenters) foreach (var index in Selection)
        {
            if (!Valid(index)) continue;
            var center = SceneCenter(index);
            if (float.IsFinite(center.X)) c.DrawEllipse(SelectionFill, SelectionPen, Screen(center), 5, 5);
        }
        if (Gizmos && Tool != "平移" && Valid(Selected) && new Rect(Bounds.Size).Contains(Screen(SceneCenter(Selected))))
            Handles(Scene.Items[Selected], default, c);
        if (gesture == Gesture.Marquee) c.DrawRectangle(SelectionFill, White, Box);
        if (ShowOutline) DrawBodyMarker(c);
        DrawMeshSnap(c);
    }

    void DrawCompass(DrawingContext c)
    {
        var compass = new Point(Bounds.Width - 57, 56);
        c.DrawEllipse(CompassFill, null, compass, 43, 43);
        for (int i = 0; i < 3; i++)
        {
            var basis = Matrix4x4.CreateLookAt(SceneNavigation.Back(Yaw, Pitch), Vector3.Zero, Vector3.UnitY);
            var projected = Vector3.TransformNormal(Axes[i], basis);
            var tip = new Point(compass.X + projected.X * 30, compass.Y - projected.Y * 30);
            compassTips[i] = tip;
            c.DrawLine(RotationPens[i], compass, tip);
            c.DrawEllipse(Colors[i], null, tip, 8, 8);
            var label = AxisLabels[i];
            c.DrawText(label, new Point(tip.X - label.Width / 2, tip.Y - label.Height / 2));
        }
    }

    public WriteableBitmap Preview(string kind)
    {
        var item = new Node(kind, kind);
        var doc = new Document([item]);
        var mesh = PreviewGeometry(kind);
        var center = Center(doc, item); var extent = Metadata(item).Extent;
        var camera = Matrix4x4.CreateLookAt(center + new Vector3(3, 2.4f, 5), center, Vector3.UnitY) *
            Matrix4x4.CreateOrthographic(extent, extent, .1f, 20);
        var bmp = new WriteableBitmap(new(144, 144), new(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using var buffer = bmp.Lock();
        // Asset previews are cached across environment edits. Use a fixed neutral rig.
        var current = renderer.Lighting;
        try
        {
            renderer.Lighting = new();
            renderer.Draw(mesh, camera, -10, false, 144, 144, buffer.Address, buffer.RowBytes, transparent: true);
        }
        finally { renderer.Lighting = current; }
        return bmp;
    }

    public void Dispose() { CancelNavigation(); outlineBitmap?.Dispose(); bitmap?.Dispose(); renderer.Dispose(); }
}
