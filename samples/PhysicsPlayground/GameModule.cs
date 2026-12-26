using System.Numerics;
using Maxy.Rendering;
using Maxy.Runtime;

namespace PhysicsPlayground;

public sealed class GameModule : IGameModule, ISceneGeometry, IColliderGizmos
{
    private readonly Yard yard = new(false);
    private readonly Yard icon = new(true);
    public Prefab[] Prefabs { get; } =
    [
        new("Driver", "装卸车", .55f, 2.6f, true, true, true, false, "FFCB55"),
        new("Amber", "橙箱 × 2", .9f, 2.9f, Scriptable: false, Tint: "FF9339") { RootOnly = true, MinScale = .1f, MaxScale = 5f },
        new("Cyan", "蓝箱 × 3", 1.35f, 3.8f, Scriptable: false, Tint: "37DADA") { RootOnly = true, MinScale = .1f, MaxScale = 5f },
        new("Violet", "紫箱 × 4", 1.8f, 4.7f, Scriptable: false, Tint: "C591FC") { RootOnly = true, MinScale = .1f, MaxScale = 5f }
    ];
    public string[] Scripts => [];
    internal static readonly ObjectField DriverSpeed = new("装卸车控制", "MoveSpeed", "行驶速度", 8, 1, 12, "m/s", "Speed") { Tooltip = "控制装卸车的行驶速度。" };
    public ObjectField[] Fields(Document scene, Node node) => node.Kind == "Driver" ? [DriverSpeed] : [];

    internal static readonly Vector3 DriverHalf = new(.62f, .48f, .62f);
    internal const float Side = .9f;
    internal static int Count(string kind) => kind switch
    {
        "Amber" => 2,
        "Cyan" => 3,
        "Violet" => 4,
        _ => 1
    };
    internal static Vector3 CrateCenter(Node node, int row)
        => Vector3.Transform(new Vector3(0, (row + .5f) * Side, 0), node.Local);

    // The local pivot is the middle of the bottom face. Validate the entire stack
    // with an oriented box so an airborne stack can pass over another object.
    internal readonly struct Bounds(Vector3 position, Vector3 half, Quaternion rotation)
    {
        readonly Vector3 center = position;
        public Bounds(Node node) : this(
            node.Kind == "Driver" ? node.Translation + Vector3.UnitY * .51f :
                Vector3.Transform(new Vector3(0, Count(node.Kind) * Side / 2, 0), node.Local),
            node.Kind == "Driver" ? DriverHalf : node.Scaling * new Vector3(1, Count(node.Kind), 1) * (Side / 2),
            node.Rotation) { }

        private readonly Vector3 x = Vector3.Transform(Vector3.UnitX, rotation);
        private readonly Vector3 y = Vector3.Transform(Vector3.UnitY, rotation);
        private readonly Vector3 z = Vector3.Transform(Vector3.UnitZ, rotation);

        public bool OutsideDock(Vector3 prior) =>
            MathF.Abs(center.X) > MathF.Max(7.0001f - Radius(Vector3.UnitX), MathF.Abs(prior.X)) ||
            MathF.Abs(center.Z) > MathF.Max(5.0001f - Radius(Vector3.UnitZ), MathF.Abs(prior.Z)) ||
            center.Y < MathF.Min(Radius(Vector3.UnitY) - .0001f, prior.Y);

        private float Radius(Vector3 axis) =>
            half.X * MathF.Abs(Vector3.Dot(axis, x)) +
            half.Y * MathF.Abs(Vector3.Dot(axis, y)) +
            half.Z * MathF.Abs(Vector3.Dot(axis, z));

        public void CheckDock(Node n)
        {
            if (MathF.Abs(center.X) + Radius(Vector3.UnitX) > 7.0001f ||
                MathF.Abs(center.Z) + Radius(Vector3.UnitZ) > 5.0001f)
                throw new InvalidDataException($"{n.Name} 超出码头边界。");
            float bottom = center.Y - Radius(Vector3.UnitY);
            if (bottom < -.0001f)
                throw new InvalidDataException($"{n.Name} 穿过地板。请将位置 Y 提高到至少 {MathF.Ceiling((n.Y - bottom) * 1000) / 1000:0.###}。");
        }

        // Separating axis test: six face normals plus the nine edge cross-products.
        public bool Overlaps(Bounds other)
        {
            ReadOnlySpan<Vector3> first = [x, y, z], second = [other.x, other.y, other.z];
            foreach (var a in first)
            {
                if (Separated(other, a)) return false;
                foreach (var b in second)
                    if (Separated(other, Vector3.Cross(a, b))) return false;
            }
            foreach (var b in second) if (Separated(other, b)) return false;
            return true;
        }

        private bool Separated(Bounds other, Vector3 axis)
        {
            float length = axis.Length();
            return length > 1e-5f && MathF.Abs(Vector3.Dot(center - other.center, axis)) >=
                Radius(axis) + other.Radius(axis) - .0001f * length;
        }
    }

    public void Validate(Document scene)
    {
        scene.Validate();
        if (scene.Items.Length is < 2 or > 64 || scene.Items.Count(n => n.Kind == "Driver") != 1)
            throw new InvalidDataException("保留一辆装卸车和至少一组货箱，最多 64 个对象。");
        _ = DriverSpeed.Read(scene.Items.Single(n => n.Kind == "Driver"));

        var bounds = new Bounds[scene.Items.Length];
        for (int i = 0; i < scene.Items.Length; i++)
        {
            var n = scene.Items[i];
            if (!Prefabs.Any(p => p.Kind == n.Kind) || n.Parent != null)
                throw new InvalidDataException($"{n.Name} 必须是独立的码头预制体。");
            if (n.Kind == "Driver" && (n.Y != 0 || n.Pitch != 0 || n.Roll != 0 || n.Scaling != Vector3.One))
                throw new InvalidDataException("装卸车在码头平面上行驶，车身尺寸固定，只支持 XZ 移动和绕 Y 轴转向。");
            var scale = n.Scaling;
            if (scale.X is < .1f or > 5 || scale.Y is < .1f or > 5 || scale.Z is < .1f or > 5)
                throw new InvalidDataException($"{n.Name} 的各轴缩放范围为 0.1–5。");
            bounds[i] = new Bounds(n);
            bounds[i].CheckDock(n);
            for (int j = 0; j < i; j++)
                if (bounds[i].Overlaps(bounds[j]))
                    throw new InvalidDataException($"请移开互相重叠的 {n.Name} 和 {scene.Items[j].Name}。");
        }
    }

    public IPlaySession Start(Document scene)
    {
        Validate(scene);
        return new Session(scene);
    }

    public List<Vertex> Build(Document scene, IPlaySession? game, float time, bool preview)
        => (preview ? icon : yard).Build(scene, game as Session, time);

    public Vertex[] WorldVertices(Document scene, IPlaySession? game, float time, int index)
        => icon.ObjectMesh(scene, game as Session, time, scene.Items[index]);

    public void DrawColliders(Document scene, IPlaySession? game, Gizmos gizmos)
    {
        foreach (var node in scene.Items)
        {
            if (node.Kind == "Driver")
                gizmos.Box(node.Translation + Vector3.UnitY * .51f, DriverHalf * 2, node.Rotation);
            else
                for (int i = 0; i < Count(node.Kind); i++)
                    gizmos.Box(CrateCenter(node, i), Side * node.Scaling, node.Rotation);
        }
    }

    public void Dispose() { }
}
