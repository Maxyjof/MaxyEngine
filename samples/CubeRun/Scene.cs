using System.Numerics;
using Maxy.Runtime;

namespace CubeRun;

// Rules specific to the island and its XZ movement plane. Other modules are not subject to them.
internal static class CubeRules
{
    public static bool Decoration(Node n) => n.Kind is "Pine" or "Rock" or "Cube";

    // Test both objects' local axes so a rotated, stretched pillar still has a rectangular footprint.
    private readonly record struct Footprint(Vector2 X, Vector2 Z, Vector2 Half)
    {
        public static Footprint For(Node n)
        {
            var (sin, cos) = MathF.SinCos(n.Kind == "Player" ? 0 : n.Yaw * MathF.PI / 180);
            return new(new(cos, -sin), new(sin, cos), .575f * new Vector2(n.Scaling.X, n.Scaling.Z));
        }

        private float Radius(Vector2 axis) =>
            Half.X * MathF.Abs(Vector2.Dot(X, axis)) + Half.Y * MathF.Abs(Vector2.Dot(Z, axis));

        public bool SeparatedFrom(Footprint other, Vector2 delta) =>
            MathF.Abs(Vector2.Dot(X, delta)) >= Half.X + other.Radius(X) ||
            MathF.Abs(Vector2.Dot(Z, delta)) >= Half.Y + other.Radius(Z);
    }

    public static void Validate(Document scene)
    {
        scene.Validate();
        if (scene.Items is not { Length: >= 3 and <= 64 } ||
            scene.Items.Any(i => i == null || string.IsNullOrWhiteSpace(i.Name)) ||
            scene.Items.Count(i => i.Kind == "Player") != 1 ||
            scene.Items.Count(i => i.Kind == "Goal") != 1 ||
            !scene.Items.Any(i => i.Kind == "Gem"))
            throw new InvalidDataException("Cube Run 需包含一名玩家、一个传送门和至少一枚晶体。");
        _ = GameModule.PlayerSpeed.Read(scene.Items.Single(i => i.Kind == "Player"));

        foreach (var item in scene.Items)
        {
            if (!Decoration(item) && item.Kind is not ("Gem" or "Player" or "Goal" or "Wall"))
                throw new InvalidDataException($"不支持的预制体 {item.Kind}");
            if (!Decoration(item) && (item.Parent != null || item.Y != 0 || item.Pitch != 0 || item.Roll != 0 ||
                Math.Abs(item.X) > 6.4f || Math.Abs(item.Z) > 4.4f))
                throw new InvalidDataException($"{item.Name} 需落在平台内，不可倾斜或设父级。");
            if (item.Kind == "Player" && item.Scaling != Vector3.One)
                throw new InvalidDataException("玩家的碰撞尺寸固定，缩放必须为 (1, 1, 1)。");
            if (!Decoration(item) && (item.Scaling.X is < .5f or > 2 ||
                item.Scaling.Y is < .5f or > 2 || item.Scaling.Z is < .5f or > 2))
                throw new InvalidDataException($"{item.Name} 每个轴的缩放须在 0.5 到 2 之间。");
            if (item.Script == null || (item.Script != "" &&
                (!ScriptCatalog.Contains(item.Script) || item.Kind is "Player" or "Wall" or "Goal")))
                throw new InvalidDataException($"{item.Name} 无法挂载脚本 {item.Script}");
        }

        var gameplay = scene.Items.Where(n => !Decoration(n)).ToArray();
        var footprints = gameplay.Select(Footprint.For).ToArray();
        for (var i = 0; i < gameplay.Length; i++)
            for (var j = i + 1; j < gameplay.Length; j++)
            {
                var a = gameplay[i];
                var b = gameplay[j];
                var delta = a.Position - b.Position;
                if (!footprints[i].SeparatedFrom(footprints[j], delta) && !footprints[j].SeparatedFrom(footprints[i], delta))
                    throw new InvalidDataException($"{a.Name} 和 {b.Name} 太近，请移开");
            }
    }
}
