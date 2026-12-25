using System.Numerics;

namespace Maxy;

/// <summary>Local TRS using the row-vector convention of System.Numerics.</summary>
public sealed class Transform
{
    private readonly List<Transform> children = [];
    private Transform? parent;
    private Vector3 position;
    private Quaternion rotation = Quaternion.Identity;
    private Vector3 scale = Vector3.One;

    internal Transform(Entity entity)
    {
        Entity = entity;
        Children = children.AsReadOnly();
    }

    public Entity Entity { get; }
    public IReadOnlyList<Transform> Children { get; }

    /// <summary>Reparenting preserves local coordinates.</summary>
    public Transform? Parent
    {
        get => parent;
        set
        {
            Entity.CheckAlive();
            if (value == parent) return;
            if (value != null)
            {
                value.Entity.CheckAlive();
                if (value.Entity.World != Entity.World)
                    throw new InvalidOperationException("Parents must belong to the same world.");
                for (var node = value; node != null; node = node.parent)
                    if (node == this)
                        throw new InvalidOperationException("A transform cannot parent itself or its ancestors.");
            }

            Detach();
            parent = value;
            parent?.children.Add(this);
        }
    }

    internal void Detach()
    {
        parent?.children.Remove(this);
        parent = null;
    }

    private Vector3 Validate(Vector3 value)
    {
        Entity.CheckAlive();
        if (!float.IsFinite(value.X) || !float.IsFinite(value.Y) || !float.IsFinite(value.Z))
            throw new ArgumentOutOfRangeException(nameof(value));
        return value;
    }

    public Vector3 Position { get => position; set => position = Validate(value); }
    public Vector3 Scale { get => scale; set => scale = Validate(value); }
    public Quaternion Rotation
    {
        get => rotation;
        set
        {
            Entity.CheckAlive();
            var length = value.LengthSquared();
            if (!float.IsFinite(length) || length < 1e-16f)
                throw new ArgumentOutOfRangeException(nameof(value));
            rotation = Quaternion.Normalize(value);
        }
    }

    public Matrix4x4 LocalMatrix => Matrix4x4.CreateScale(scale)
        * Matrix4x4.CreateFromQuaternion(rotation)
        * Matrix4x4.CreateTranslation(position);

    public Matrix4x4 WorldMatrix
    {
        get
        {
            var matrix = LocalMatrix;
            for (var node = parent; node != null; node = node.parent)
                matrix *= node.LocalMatrix;
            return matrix;
        }
    }

    public Vector3 WorldPosition => WorldMatrix.Translation;
}
