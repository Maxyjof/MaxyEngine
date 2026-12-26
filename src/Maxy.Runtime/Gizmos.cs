using System.Numerics;

namespace Maxy.Runtime;

/// <summary>Optional component callback for scene overlays. Edit-mode previews are detached instances:
/// use the supplied local space instead of Transform. Never change simulation state in this callback.</summary>
public interface IGizmoDrawer
{
    void DrawGizmos(Gizmos gizmos);
}

/// <summary>Expose collision shapes in world space. A live IPhysicsDebug session takes precedence.</summary>
public interface IColliderGizmos
{
    void DrawColliders(Document scene, IPlaySession? game, Gizmos gizmos);
}

/// <summary>Override when a module applies an additional transform outside Document.Matrix.</summary>
public interface IGizmoPose
{
    Matrix4x4 GizmoMatrix(Document scene, IPlaySession? game, Node node);
}

public readonly record struct GizmoLine(Vector3 From, Vector3 To, uint Color);

/// <summary>Scene-only wire drawing. Local coordinates include parent transforms. Color is 0xRRGGBB.</summary>
public sealed class Gizmos
{
    readonly List<GizmoLine> lines;
    readonly int limit;
    public bool IsSelected { get; }
    public bool IsPlaying { get; }
    public Matrix4x4 LocalToWorld { get; }
    public uint Color { get; set; }
    internal Gizmos(List<GizmoLine> output, Matrix4x4 matrix, bool selected, bool playing, uint color, int budget)
    {
        lines = output;
        LocalToWorld = matrix;
        IsSelected = selected;
        IsPlaying = playing;
        Color = color;
        limit = output.Count + budget;
    }

    public void Line(Vector3 a, Vector3 b) =>
        WorldLine(Vector3.Transform(a, LocalToWorld), Vector3.Transform(b, LocalToWorld));

    public void WorldLine(Vector3 a, Vector3 b)
    {
        static bool Valid(Vector3 p) => float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z);
        if (!Valid(a) || !Valid(b)) throw new ArgumentException("辅助线包含无效坐标");
        if (lines.Count >= limit) throw new InvalidOperationException("辅助线超过绘制上限");
        lines.Add(new(a, b, Color & 0xFFFFFF));
    }

    public void Box(Vector3 center, Vector3 size) => Box(center, size, Quaternion.Identity);
    public void Box(Vector3 center, Vector3 size, Quaternion rotation)
    {
        Span<Vector3> corners = stackalloc Vector3[8];
        for (int i = 0; i < 8; i++)
        {
            var sign = new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1);
            corners[i] = center + Vector3.Transform(sign * size * .5f, rotation);
            for (int axis = 1; axis <= 4; axis <<= 1)
                if ((i & axis) != 0) Line(corners[i ^ axis], corners[i]);
        }
    }

    public void Circle(Vector3 center, Vector3 normal, float radius)
    {
        var n = Vector3.Normalize(normal);
        var x = Vector3.Normalize(Vector3.Cross(n, MathF.Abs(n.Y) > .9f ? Vector3.UnitX : Vector3.UnitY));
        var z = Vector3.Cross(n, x);
        var last = center + x * radius;
        for (int i = 1; i <= 40; i++)
        {
            var (sin, cos) = MathF.SinCos(i * MathF.Tau / 40);
            var next = center + (x * cos + z * sin) * radius;
            Line(last, next);
            last = next;
        }
    }

    public void Sphere(Vector3 center, float radius)
    {
        Circle(center, Vector3.UnitX, radius);
        Circle(center, Vector3.UnitY, radius);
        Circle(center, Vector3.UnitZ, radius);
    }
}

public static partial class Playback
{
    /// <summary>Append scene overlays to a caller-owned buffer. Failed callbacks are rolled back individually.</summary>
    public static void CollectGizmos(IGameModule module, Document scene, IPlaySession? game,
        IReadOnlySet<int> selected, bool colliders, bool custom, List<GizmoLine> lines, Action<string> report)
    {
        var (state, inner) = VisualState(scene, game);
        var start = lines.Count;
        if (colliders)
        {
            try
            {
                var g = new Gizmos(lines, Matrix4x4.Identity, false, game != null, 0x65F79F, 32768);
                if (inner is IPhysicsDebug physics)
                {
                    foreach (var node in state.Items)
                    {
                        var count = physics.BodyCount(node.Id);
                        for (int j = 0; j < count; j++)
                        {
                            var body = physics.ReadBody(node.Id, j);
                            g.Box(body.Position, body.HalfExtents * 2, body.Rotation);
                        }
                    }
                }
                else if (module is IColliderGizmos source) source.DrawColliders(state, inner, g);
            }
            catch (Exception ex)
            {
                lines.RemoveRange(start, lines.Count - start);
                report("碰撞体 · " + ex.GetBaseException().Message);
            }
        }
        if (!custom) return;
        var inactive = state.InactiveIds();
        int end = lines.Count + 8192;
        for (int i = 0; i < state.Items.Length; i++)
        {
            var node = state.Items[i];
            if (inactive.Contains(node.Id)) continue;
            foreach (var (key, values) in node.Components)
            {
                if (node.DisabledComponents.Contains(key)) continue;
                if (lines.Count >= end) { report("自定义辅助线超过整帧上限"); return; }
                int checkpoint = lines.Count;
                try
                {
                    if (!Registry(module).Entries.TryGetValue(key, out var entry) || !entry.DrawsGizmos) continue;
                    Behaviour behaviour;
                    if (game is Session session)
                    {
                        if (session.GizmoInstance(node.Id, key) is not { IsAttached: true, Enabled: true } live) continue;
                        behaviour = live;
                    }
                    else
                    {
                        behaviour = entry.Factory();
                        foreach (var (name, field) in entry.Fields)
                            field.Set(behaviour, values.GetValueOrDefault(name, field.Default));
                        entry.ApplyTyped(behaviour, node, key);
                    }
                    var matrix = module is IGizmoPose pose ? pose.GizmoMatrix(state, inner, node) : state.Matrix(node);
                    ((IGizmoDrawer)behaviour).DrawGizmos(new Gizmos(lines, matrix, selected.Contains(i), game != null,
                        0x52DBFF, Math.Min(2048, end - lines.Count)));
                }
                catch (Exception ex)
                {
                    lines.RemoveRange(checkpoint, lines.Count - checkpoint);
                    report($"{node.Name} · {key} · {ex.GetBaseException().Message}");
                }
            }
        }
    }
}
