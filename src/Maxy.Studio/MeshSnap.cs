using System.Numerics;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using Maxy.Rendering;
using Maxy.Runtime;

namespace Maxy.Studio;

sealed partial class Viewport
{
    enum MeshMode { None, Vertex, Surface }
    MeshMode meshMode;
    bool heldV;
    Vector3? vertexHint;
    readonly record struct Anchor(int Index, Vector3 Position);
    sealed record SnapDrag(MeshMode Mode, Vector3 Source, Vertex[][] Geometry, bool[] Moving)
    {
        public Vector3? Destination;
        public string Hint = "";
        public bool Invalid;
    }
    SnapDrag? snapDrag;

    public bool VertexSnap
    {
        get => meshMode == MeshMode.Vertex;
        set { if (value || VertexSnap) meshMode = value ? MeshMode.Vertex : MeshMode.None; RefreshSnapHover(); }
    }
    public bool SurfaceSnap
    {
        get => meshMode == MeshMode.Surface;
        set { if (value || SurfaceSnap) meshMode = value ? MeshMode.Surface : MeshMode.None; RefreshSnapHover(); }
    }
    MeshMode SnapMode(KeyModifiers keys) =>
        Tool != "移动" || GameTab ? MeshMode.None :
        heldV ? MeshMode.Vertex :
        keys.HasFlag(KeyModifiers.Control | KeyModifiers.Shift) ? MeshMode.Surface : meshMode;

    void MeshSnapKey(KeyEventArgs e, bool down)
    {
        if (GameTab || e.Handled) return;
        if (down && e.Key == Key.Escape && snapDrag != null)
        {
            e.Handled = true;
            CancelMeshDrag();
        }
        if (e.Key != Key.V || (down && (e.KeyModifiers != KeyModifiers.None || Tool != "移动" || gesture != Gesture.None))) return;
        heldV = down;
        RefreshSnapHover();
        e.Handled = true;
    }

    void ClearSnapHover()
    {
        heldV = false;
        vertexHint = null;
    }

    void RefreshSnapHover()
    {
        var before = vertexHint;
        vertexHint = gesture == Gesture.None && SnapMode(KeyModifiers.None) == MeshMode.Vertex && IsPointerOver
            ? SnapSource(last)?.Position : null;
        if (before != vertexHint) InvalidateVisual();
    }

    void CancelMeshDrag()
    {
        snapDrag = null;
        gesture = Gesture.None;
        if (moved && initial != null) Move?.Invoke(initial.Items, true);
        moved = false;
        initial = null;
        if (captured?.Captured == this) captured.Capture(null);
        captured = null;
        InvalidateVisual();
    }

    Anchor? SnapSource(Point p) =>
        NearestVertex(p, i => Valid(Selected) && i != Selected && !Selection.Contains(i) ? [] : WorldVertices(i));

    Anchor? NearestVertex(Point pointer, Func<int, Vertex[]> vertices)
    {
        var matrix = Camera;
        var width = Bounds.Width * .5;
        var height = Bounds.Height * .5;
        double best = 16 * 16;
        float depth = float.PositiveInfinity;
        Anchor? answer = null;
        for (int i = 0; i < Scene.Items.Length; i++)
        foreach (var vertex in vertices(i))
        {
            var clip = Vector4.Transform(new Vector4(vertex.Position, 1), matrix);
            if (!(clip.W > 0 && clip.Z >= 0 && clip.Z <= clip.W)) continue;
            var dx = (1 + clip.X / clip.W) * width - pointer.X;
            var dy = (1 - clip.Y / clip.W) * height - pointer.Y;
            var distance = dx * dx + dy * dy;
            if (distance > best || (distance == best && clip.Z / clip.W >= depth)) continue;
            best = distance;
            depth = clip.Z / clip.W;
            answer = new(i, vertex.Position);
        }
        return answer;
    }

    void BeginMeshDrag(MeshMode mode, Vector3 source)
    {
        // Freeze both sides of the pick at press time. Exclude every descendant
        // of a moving root, even if it is not itself selected.
        var roots = affected.Select(i => Scene.Items[i].Id).ToHashSet();
        var byId = Scene.Items.ToDictionary(n => n.Id);
        bool Moving(Node node)
        {
            while (!roots.Contains(node.Id))
            {
                if (node.Parent is not Guid parent) return false;
                node = byId[parent];
            }
            return true;
        }
        var geometry = Enumerable.Range(0, Scene.Items.Length).Select(WorldVertices).ToArray();
        snapDrag = new(mode, source, geometry, Scene.Items.Select(Moving).ToArray());
        vertexHint = null;
    }

    (Vector3 Contact, Vector3 Normal, string Target)? Surface(Point p, SnapDrag drag)
    {
        var (ray, dir) = Ray(p);
        var camera = Camera;
        float best = float.PositiveInfinity;
        Vector3 normal = default;
        int target = -1;
        for (int i = 0; i < drag.Geometry.Length; i++)
        {
            if (drag.Moving[i]) continue;
            var mesh = drag.Geometry[i];
            for (int k = 0; k + 2 < mesh.Length; k += 3)
            {
                var a = mesh[k].Position;
                var b = mesh[k + 1].Position;
                var c = mesh[k + 2].Position;
                var distance = TriangleHit(ray, dir, a, b, c);
                if (distance >= best) continue;
                var clip = Vector4.Transform(new Vector4(ray + dir * distance, 1), camera);
                if (clip.W <= 0 || clip.Z < 0 || clip.Z > clip.W) continue;
                best = distance;
                target = i;
                normal = Vector3.Normalize(Vector3.Cross(b - a, c - a));
                if (Vector3.Dot(dir, normal) > 0) normal = -normal;
            }
        }
        if (target >= 0) return (ray + dir * best, normal, Scene.Items[target].Name);
        if (dir.Y >= -.001f || ray.Y < 0) return null;
        var ground = ray - dir * (ray.Y / dir.Y);
        var g = Vector4.Transform(new Vector4(ground, 1), camera);
        return g.W > 0 && g.Z >= 0 && g.Z <= g.W ? (ground, Vector3.UnitY, "地面 Y = 0") : null;
    }

    Node[] SnapItems(Document start, Point p)
    {
        var drag = snapDrag!;
        drag.Destination = null;
        drag.Invalid = false;
        Vector3 offset;
        if (drag.Mode == MeshMode.Vertex)
        {
            drag.Hint = "顶点吸附    移到另一对象的顶点";
            if (NearestVertex(p, i => drag.Moving[i] ? [] : drag.Geometry[i]) is not { } target) return start.Items;
            drag.Destination = target.Position;
            drag.Hint = "顶点吸附    " + start.Items[target.Index].Name;
            offset = target.Position - drag.Source;
        }
        else
        {
            drag.Hint = "表面吸附    移到网格或地面";
            if (Surface(p, drag) is not { } hit) return start.Items;
            // Keep the object's orientation. Its supporting plane, rather than its
            // pivot, must touch the target so a rotated or scaled mesh stays outside.
            float support = float.PositiveInfinity;
            for (int i = 0; i < drag.Geometry.Length; i++)
                if (drag.Moving[i])
                    foreach (var v in drag.Geometry[i])
                        support = MathF.Min(support, Vector3.Dot(v.Position - drag.Source, hit.Normal));
            if (!float.IsFinite(support)) return start.Items;
            offset = hit.Contact - drag.Source - hit.Normal * support;
            drag.Destination = hit.Contact;
            drag.Hint = "表面吸附    " + hit.Target;
        }
        Node[] Reject(string reason)
        {
            drag.Hint = reason;
            drag.Invalid = true;
            return start.Items;
        }
        if (affected.Any(i => Metadata(start.Items[i]).Grounded) && Math.Abs(offset.Y) > .0001f)
            return Reject("该选择包含固定高度对象，不能垂直吸附");
        var items = start.Items.ToArray();
        foreach (var i in affected)
        {
            var node = items[i];
            var delta = offset;
            if (node.Parent is Guid parent)
            {
                if (!Matrix4x4.Invert(start.Matrix(start.Items.First(n => n.Id == parent)), out var inv))
                    return Reject("父对象变换不可逆");
                delta = Vector3.TransformNormal(offset, inv);
            }
            var local = node.Translation + delta;
            if (Metadata(node).Grounded) local.Y = 0;
            if (!float.IsFinite(local.LengthSquared()) ||
                Math.Max(Math.Max(Math.Abs(local.X), Math.Abs(local.Y)), Math.Abs(local.Z)) > 200)
                return Reject("超出编辑范围");
            items[i] = node with { X = local.X, Y = local.Y, Z = local.Z };
        }
        try { module.Validate(start with { Items = items }); }
        catch (Exception ex) { return Reject(ex.GetBaseException().Message); }
        return items;
    }

    static readonly Pen SnapGuide = new(Brush.Parse("#C3F7FF"), 1.5, DashStyle.Dash);
    static readonly Pen SnapMarker = new(Brush.Parse("#59F2FF"), 2);
    static readonly Pen SnapAlert = new(Brush.Parse("#FF866F"), 2);

    void DrawMeshSnap(DrawingContext c)
    {
        if (Tool != "移动") return;
        if (snapDrag == null && vertexHint is { } hover)
            c.DrawEllipse(CompassFill, SnapMarker, Screen(hover), 6, 6);
        if (snapDrag is not { } drag) return;
        var from = Screen(drag.Source);
        c.DrawEllipse(CompassFill, White, from, 4, 4);
        var marker = drag.Invalid ? SnapAlert : SnapMarker;
        var target = drag.Destination is { } point ? Screen(point) : last;
        c.DrawLine(SnapGuide, from, target);
        c.DrawRectangle(CompassFill, marker, new Rect(target.X - 6, target.Y - 6, 12, 12));
        string text = drag.Hint.Length > 36 ? drag.Hint[..35] + "…" : drag.Hint;
        if (text.Length == 0) return;
        var label = new FormattedText(text + "    Esc 取消", System.Globalization.CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight, new Typeface("Microsoft YaHei UI"), 12, marker.Brush!);
        var left = Math.Max(0, (Bounds.Width - label.Width) * .5);
        c.DrawRectangle(Brush.Parse("#E1212730"), null, new Rect(left - 9, 8, label.Width + 18, label.Height + 9), 3, 3);
        c.DrawText(label, new Point(left, 12));
    }
}
