using System.Numerics;
using Avalonia;
using Avalonia.Media;
using Maxy.Runtime;

namespace Maxy.Studio;

sealed partial class Viewport
{
    (Guid Id, int Index)? monitoredBody;
    FormattedText? bodyBadge;
    static readonly Pen BodyPen = new(Brush.Parse("#67F0FF"), 1.5);
    static readonly IBrush BadgeBackground = Brush.Parse("#EE10252D");
    internal bool BodyMarkerVisible { get; private set; }

    internal void TrackBody((Guid Id, int Index)? body)
    {
        if (monitoredBody == body) return;
        monitoredBody = body;
        BodyMarkerVisible = false;
        bodyBadge = body is { } b ? new FormattedText($"刚体 {b.Index + 1}",
            System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface("Microsoft YaHei UI"), 11, Brushes.White) : null;
        InvalidateVisual();
    }

    void DrawBodyMarker(DrawingContext c)
    {
        BodyMarkerVisible = false;
        if (bodyBadge == null || monitoredBody is not { } target || Game == null ||
            Playback.VisualState(Scene, Game).Game is not IPhysicsDebug debug ||
            target.Index >= debug.BodyCount(target.Id)) return;
        var point = Screen(debug.ReadBody(target.Id, target.Index).Position);
        if (!new Rect(Bounds.Size).Contains(point)) return;
        var width = bodyBadge.Width + 14;
        var x = point.X + 32 + width < Bounds.Width ? point.X + 30 : point.X - 30 - width;
        var y = point.Y > 55 ? point.Y - 48 : point.Y + 26;
        var box = new Rect(x, y, width, 22);
        c.DrawLine(BodyPen, point, box.Center);
        c.DrawEllipse(BadgeBackground, BodyPen, point, 4, 4);
        c.DrawRectangle(BadgeBackground, BodyPen, box, 4, 4);
        c.DrawText(bodyBadge, new Point(x + 7, y + (22 - bodyBadge.Height) / 2));
        BodyMarkerVisible = true;
    }

    internal bool ShowColliders, ShowFrustum, ShowCustomGizmos = true;
    internal float PreviewAspect => GameAspect;
    internal float GamePreviewAspect
    {
        get;
        set
        {
            if (value == field) return;
            field = value;
            if (ShowFrustum) InvalidateVisual();
        }
    }

    // One projection shared by the game image and its wireframe overlay.
    static Matrix4x4 GameProjection(float aspect)
    {
        var eye = SceneNavigation.Back(.13f, 1.02f) * SceneNavigation.EyeDistance(19, aspect);
        return Matrix4x4.CreateLookAt(eye, Vector3.Zero, Vector3.UnitY)
            * Matrix4x4.CreatePerspectiveFieldOfView(.77f, Math.Max(.1f, aspect), .08f, 300f);
    }

    static void AddFrustum(List<GizmoLine> lines, float aspect)
    {
        var camera = GameProjection(aspect);
        if (!Matrix4x4.Invert(camera, out var inverse)) return;
        // A third rectangle at the target complements the actual near/far planes:
        // the near plane is tiny and the far one is usually outside the scene view.
        Span<Vector3> corners = stackalloc Vector3[12];
        for (int layer = 0; layer < 3; layer++)
        {
            float depth = layer switch { 0 => 0, 1 => 1, _ => camera.M43 / camera.M44 };
            for (int i = 0; i < 4; i++)
            {
                var clip = new Vector4(i is 0 or 3 ? -1 : 1, i < 2 ? -1 : 1, depth, 1);
                var p = Vector4.Transform(clip, inverse);
                corners[layer * 4 + i] = new Vector3(p.X, p.Y, p.Z) / p.W;
            }
        }
        for (int i = 0; i < 4; i++)
        {
            int j = (i + 1) % 4;
            lines.Add(new(corners[i], corners[j], 0x86C4FF));
            lines.Add(new(corners[i + 4], corners[j + 4], 0x86C4FF));
            lines.Add(new(corners[i], corners[i + 4], 0x86C4FF));
            lines.Add(new(corners[i + 8], corners[j + 8], 0xF5FAFF));
        }
    }

    // Clip before dividing by W, including segments crossing the eye plane.
    static bool ClipWire(ref Vector4 a, ref Vector4 b)
    {
        static float Distance(Vector4 v, int plane) => plane switch
        {
            0 => v.Z, 1 => v.W - v.Z, 2 => v.W + v.X, 3 => v.W - v.X,
            4 => v.W + v.Y, _ => v.W - v.Y
        };
        for (int i = 0; i < 6; i++)
        {
            float x = Distance(a, i), y = Distance(b, i);
            if (!float.IsFinite(x) || !float.IsFinite(y) || (x < 0 && y < 0)) return false;
            if (x < 0 || y < 0)
            {
                var p = Vector4.Lerp(a, b, (float)(x / ((double)x - y)));
                if (x < 0) a = p; else b = p;
            }
        }
        return a.W > 1e-6f && b.W > 1e-6f;
    }

    readonly List<GizmoLine> wires = [];
    readonly Dictionary<uint, Pen> wirePens = [];
    internal int DrawnWires { get; private set; }
    internal string? GizmoError { get; private set; }

    void DrawSceneGizmos(DrawingContext c, Matrix4x4 camera)
    {
        DrawnWires = 0;
        GizmoError = null;
        if (!ShowColliders && !ShowFrustum && !ShowCustomGizmos) return;
        wires.Clear();
        if (ShowColliders || ShowCustomGizmos)
            Playback.CollectGizmos(module, Scene, Game, Selection, ShowColliders, ShowCustomGizmos,
                wires, message => GizmoError ??= message);
        if (ShowFrustum) AddFrustum(wires, GamePreviewAspect > 0 ? GamePreviewAspect : GameAspect);
        Point Project(Vector4 p) => new((1 + p.X / p.W) * Bounds.Width / 2, (1 - p.Y / p.W) * Bounds.Height / 2);
        foreach (var line in wires)
        {
            var a = Vector4.Transform(new Vector4(line.From, 1), camera);
            var b = Vector4.Transform(new Vector4(line.To, 1), camera);
            if (!ClipWire(ref a, ref b)) continue;
            uint rgb = line.Color;
            if (!wirePens.TryGetValue(rgb, out var pen))
            {
                if (wirePens.Count >= 128) wirePens.Clear();
                wirePens[rgb] = pen = new(new SolidColorBrush(Color.FromUInt32(0xDB000000 | rgb)), 1.35);
            }
            c.DrawLine(pen, Project(a), Project(b));
            DrawnWires++;
        }
        if (GizmoError != null)
        {
            string warning = "Gizmos · " + GizmoError.ReplaceLineEndings(" ");
            if (warning.Length > 90) warning = warning[..90] + "…";
            var text = new FormattedText(warning, System.Globalization.CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, new Typeface("Segoe UI"), 12, Brushes.Orange)
                { MaxTextWidth = Math.Max(40, Bounds.Width - 100) };
            c.DrawRectangle(Brushes.Black, null, new Rect(50, 8, text.Width + 12, text.Height + 8), 3, 3);
            c.DrawText(text, new Point(56, 12));
        }
    }

    internal static void VerifyFrustum()
    {
        foreach (float aspect in new[] { .5625f, 1, 16 / 9f, 3 })
        {
            var lines = new List<GizmoLine>();
            AddFrustum(lines, aspect);
            if (lines.Count != 16) throw new Exception("Missing game frustum");
            foreach (var segment in lines)
            {
                var clip = Vector4.Transform(new Vector4(segment.From, 1), GameProjection(aspect));
                if (clip.W <= 0 || MathF.Abs(MathF.Abs(clip.X / clip.W) - 1) > .001f ||
                    MathF.Abs(MathF.Abs(clip.Y / clip.W) - 1) > .001f) throw new Exception("Game frustum mismatch");
            }
        }
        var a = new Vector4(0, 0, -1, -1);
        var b = new Vector4(0, 0, .5f, 1);
        if (!ClipWire(ref a, ref b) || Math.Abs(a.Z) > 1e-5f) throw new Exception("Near plane wire clipping");
    }
}
