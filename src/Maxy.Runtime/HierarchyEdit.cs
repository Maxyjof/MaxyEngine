using System.Numerics;

namespace Maxy.Runtime;

/// <summary>Immutable scene tree operations for editor tools. IDs are stable across reordering.</summary>
public static class HierarchyEdit
{
    /// <summary>Move the selected subtree roots in tree order, keeping their world transforms.
    /// The optional anchor must be a sibling at the destination. Without one, append to the siblings.
    /// Throws InvalidDataException when the resulting pose cannot be represented by a Node.</summary>
    public static Document Move(Document scene, IEnumerable<Guid> ids, Guid? parent,
        Guid? anchor = null, bool after = false)
    {
        scene.Validate();
        var byId = scene.Items.ToDictionary(n => n.Id);
        var wanted = ids.ToHashSet();
        if (wanted.Count == 0) return scene;
        if (!wanted.IsSubsetOf(byId.Keys) || parent is Guid p && !byId.ContainsKey(p))
            throw new InvalidDataException("找不到要移动的对象或目标父级。");
        if (anchor is Guid a && (!byId.TryGetValue(a, out var sibling) || sibling.Parent != parent))
            throw new InvalidDataException("插入位置不属于目标父级。");

        // Never detach a selected descendant from its selected ancestor.
        var children = scene.Items.ToLookup(n => n.Parent);
        var stack = new Stack<Node>(children[null].Reverse());
        var roots = new List<Node>();
        while (stack.TryPop(out var node))
        {
            if (wanted.Contains(node.Id)) roots.Add(node);
            else foreach (var child in children[node.Id].Reverse()) stack.Push(child);
        }
        var moving = roots.Select(n => n.Id).ToHashSet();
        if (anchor is Guid position && moving.Contains(position))
            throw new InvalidDataException("请拖到选区外的插入位置。");
        for (var current = parent; current is Guid id; current = byId[id].Parent)
            if (moving.Contains(id)) throw new InvalidDataException("不能把对象移到自身或其后代下面。");

        var inverse = Matrix4x4.Identity;
        var target = Matrix4x4.Identity;
        if (parent is Guid targetId && roots.Any(n => n.Parent != parent))
        {
            target = scene.Matrix(byId[targetId]);
            if (!Matrix4x4.Invert(target, out inverse))
                throw new InvalidDataException("目标父级的世界矩阵不可逆。");
        }
        var result = scene.Items.Where(n => !moving.Contains(n.Id)).ToList();
        int slot = anchor is Guid marker
            ? result.FindIndex(n => n.Id == marker) + (after ? 1 : 0)
            : result.Count;
        result.InsertRange(slot, roots.Select(n => n.Parent == parent ? n :
            Reparent(n, parent, scene.Matrix(n), inverse, target)));
        // Adjacent sibling drops can have no visual effect even when unrelated nodes interleave.
        if (roots.All(n => n.Parent == parent) &&
            children[parent].SequenceEqual(result.Where(n => n.Parent == parent))) return scene;
        var next = scene with { Items = [.. result] };
        next.Validate();
        return next;
    }

    static Node Reparent(Node node, Guid? parent, Matrix4x4 world, Matrix4x4 inverse, Matrix4x4 target)
    {
        // System.Numerics uses row vectors. The new local matrix is world * inverse(parent).
        var m = world * inverse;
        Vector3 x = new(m.M11, m.M12, m.M13), y = new(m.M21, m.M22, m.M23), z = new(m.M31, m.M32, m.M33);
        var scale = new Vector3(x.Length(), y.Length(), z.Length());
        if (!float.IsFinite(scale.X + scale.Y + scale.Z) || scale.X <= 0 || scale.Y <= 0 || scale.Z <= 0)
            throw new InvalidDataException($"{node.Name} 的目标缩放无效。");
        x /= scale.X;
        y /= scale.Y;
        z /= scale.Z;
        // Inverse of Node.Rotation (yaw, pitch, roll), including the vertical pole.
        float cosPitch = float.Hypot(z.X, z.Z);
        const float degrees = 180 / MathF.PI;
        var next = node with
        {
            Parent = parent, X = m.M41, Y = m.M42, Z = m.M43,
            Pitch = MathF.Atan2(-z.Y, cosPitch) * degrees,
            Yaw = (cosPitch < 1e-5f ? MathF.Atan2(-x.Z, x.X) : MathF.Atan2(z.X, z.Z)) * degrees,
            Roll = cosPitch < 1e-5f ? 0 : MathF.Atan2(x.Y, y.Y) * degrees,
            Scale = scale.X, ScaleY = scale.Y / scale.X, ScaleZ = scale.Z / scale.X
        };
        // Decomposition alone can silently discard shear under rotated, non-uniform parents.
        if (!Equivalent(m, next.Local) || !Equivalent(world, next.Local * target))
            throw new InvalidDataException($"{node.Name} 无法保持世界变换。请检查父级的非等比缩放与旋转。");
        return next;
    }

    static bool Equivalent(Matrix4x4 a, Matrix4x4 b)
    {
        static bool Close(Vector3 expected, Vector3 actual) =>
            Vector3.Distance(expected, actual) <= .00005f * Math.Max(.001f, expected.Length());
        return Close(new(a.M11, a.M12, a.M13), new(b.M11, b.M12, b.M13))
            && Close(new(a.M21, a.M22, a.M23), new(b.M21, b.M22, b.M23))
            && Close(new(a.M31, a.M32, a.M33), new(b.M31, b.M32, b.M33))
            && Vector3.Distance(a.Translation, b.Translation) <= .00002f * Math.Max(1, a.Translation.Length());
    }
}
