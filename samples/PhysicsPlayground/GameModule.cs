using System.Numerics;
using Maxy.Rendering;
using Maxy.Runtime;

namespace PhysicsPlayground;

public sealed class GameModule : IGameModule
{
    private readonly Yard yard = new(false);
    private readonly Yard icon = new(true);
    public Prefab[] Prefabs { get; } =
    [
        new("Driver", "装卸车", .55f, 2.6f, true, true, true, false, "FFCB55"),
        new("Amber", "橙箱 × 2", .9f, 2.9f, false, true, false, false, "FF9339"),
        new("Cyan", "蓝箱 × 3", 1.35f, 3.8f, false, true, false, false, "37DADA"),
        new("Violet", "紫箱 × 4", 1.8f, 4.7f, false, true, false, false, "C591FC")
    ];
    public string[] Scripts => [];
    internal static readonly ObjectField DriverSpeed = new("装卸车控制", "MoveSpeed", "行驶速度", 8, 1, 12, "m/s", "Speed");
    public ObjectField[] Fields(Document scene, Node node) => node.Kind == "Driver" ? [DriverSpeed] : [];

    internal const float Side = .9f;
    internal static int Count(string kind) => kind switch
    {
        "Amber" => 2,
        "Cyan" => 3,
        "Violet" => 4,
        _ => 1
    };
    internal static float Half(Node node) => node.Kind == "Driver" ? .62f : Side * node.Scale * .5f;

    public void Validate(Document scene)
    {
        scene.Validate();
        if (scene.Items.Length is < 2 or > 64 || scene.Items.Count(n => n.Kind == "Driver") != 1)
            throw new InvalidDataException("保留一辆装卸车和至少一组货箱，最多 64 个对象。");
        _ = DriverSpeed.Read(scene.Items.Single(n => n.Kind == "Driver"));

        for (int i = 0; i < scene.Items.Length; i++)
        {
            var n = scene.Items[i];
            if (!Prefabs.Any(p => p.Kind == n.Kind) || n.Parent != null || n.Y != 0 ||
                n.Scale is < .5f or > 2 || n.ScaleY != 1 || n.ScaleZ != 1 ||
                n.Pitch != 0 || n.Roll != 0 || n.Kind == "Driver" && n.Scale != 1)
                throw new InvalidDataException($"{n.Name} 需要落在地面上，只能绕 Y 轴旋转和统一缩放。");
            var radians = MathF.PI * n.Yaw / 180;
            var radius = Half(n) * (MathF.Abs(MathF.Sin(radians)) + MathF.Abs(MathF.Cos(radians)));
            if (MathF.Abs(n.X) + radius > 7 || MathF.Abs(n.Z) + radius > 5)
                throw new InvalidDataException($"{n.Name} 超出码头边界。");
            for (int j = 0; j < i; j++)
                if (Overlaps(n, scene.Items[j]))
                    throw new InvalidDataException($"请移开互相重叠的 {n.Name} 和 {scene.Items[j].Name}。");
        }
    }

    private static bool Overlaps(Node a, Node b)
    {
        var angleA = a.Yaw * MathF.PI / 180;
        var angleB = b.Yaw * MathF.PI / 180;
        var delta = new Vector2(a.X - b.X, a.Z - b.Z);
        float extent = MathF.Abs(MathF.Sin(angleA - angleB)) + MathF.Abs(MathF.Cos(angleA - angleB));
        bool Separates(float angle, float radius)
        {
            var (sin, cos) = MathF.SinCos(angle);
            return MathF.Max(MathF.Abs(cos * delta.X - sin * delta.Y),
                MathF.Abs(sin * delta.X + cos * delta.Y)) >= radius;
        }
        return !(Separates(angleA, Half(a) + Half(b) * extent) ||
                 Separates(angleB, Half(b) + Half(a) * extent));
    }

    public IPlaySession Start(Document scene)
    {
        Validate(scene);
        return new Session(scene);
    }

    public List<Vertex> Build(Document scene, IPlaySession? game, float time, bool preview)
        => (preview ? icon : yard).Build(scene, game as Session, time);

    public void Dispose() { }
}
