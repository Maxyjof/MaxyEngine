using Maxy.Runtime;

namespace CubeRun;

// Rules specific to the island and its XZ movement plane. Other modules are not subject to them.
internal static class CubeRules
{
    public static bool Decoration(Node n) => n.Kind is "Pine" or "Rock" or "Cube";

    public static void Validate(Document scene)
    {
        scene.Validate();
        if (!float.IsFinite(scene.Speed) || scene.Speed is < 1 or > 12 ||
            scene.Items is not { Length: >= 3 and <= 64 } ||
            scene.Items.Any(i => i == null || string.IsNullOrWhiteSpace(i.Name)) ||
            scene.Items.Count(i => i.Kind == "Player") != 1 ||
            scene.Items.Count(i => i.Kind == "Goal") != 1 ||
            !scene.Items.Any(i => i.Kind == "Gem"))
            throw new InvalidDataException("Cube Run 需包含一名玩家、一个传送门和至少一枚晶体，玩家速度范围为 1 到 12。");

        foreach (var item in scene.Items)
        {
            if (!Decoration(item) && item.Kind is not ("Gem" or "Player" or "Goal" or "Wall"))
                throw new InvalidDataException($"不支持的预制体 {item.Kind}");
            if (!Decoration(item) && (item.Parent != null || item.Y != 0 || item.Pitch != 0 || item.Roll != 0 ||
                item.ScaleY != 1 || item.ScaleZ != 1 || (item.Kind == "Player" && item.Scale != 1) ||
                item.Scale is < .5f or > 2 || Math.Abs(item.X) > 6.4f || Math.Abs(item.Z) > 4.4f))
                throw new InvalidDataException($"{item.Name} 需落在平台内，不可倾斜、设父级或非等比缩放。");
            if (item.Script == null || (item.Script != "" &&
                (!ScriptCatalog.Contains(item.Script) || item.Kind is "Player" or "Wall" or "Goal")))
                throw new InvalidDataException($"{item.Name} 无法挂载脚本 {item.Script}");
        }

        var gameplay = scene.Items.Where(n => !Decoration(n)).ToArray();
        for (var i = 0; i < gameplay.Length; i++)
            for (var j = i + 1; j < gameplay.Length; j++)
            {
                var a = gameplay[i];
                var b = gameplay[j];
                var delta = a.Position - b.Position;
                if (Math.Max(Math.Abs(delta.X), Math.Abs(delta.Y)) < .575f * (a.Scale + b.Scale))
                    throw new InvalidDataException($"{a.Name} 和 {b.Name} 太近，请移开");
            }
    }
}
