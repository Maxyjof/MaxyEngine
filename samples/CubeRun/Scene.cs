using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CubeRun;

public record Item(string Name, string Kind, float X, float Z, float Y = 0, float Yaw = 0, float Scale = 1, string Script = "")
{
    [JsonIgnore] public Vector2 Position => new(X, Z);
}

public record Scene(float Speed, Item[] Items)
{
    [JsonIgnore] public int Total => Items.Count(i => i.Kind == "Gem");
    public static Scene Load(string file)
    {
        var scene = JsonSerializer.Deserialize<Scene>(File.ReadAllText(file))
            ?? throw new InvalidDataException("Empty scene");
        scene.Validate();
        return scene;
    }

    public void Validate()
    {
        if (Speed is < 1 or > 12 || Items is not { Length: >= 3 and <= 64 } ||
            Items.Any(i => i == null || string.IsNullOrWhiteSpace(i.Name) || Math.Abs(i.X) > 6.4 || Math.Abs(i.Z) > 4.4 || !float.IsFinite(i.Yaw) || i.Scale is < .5f or > 2 || i.Y is < 0 or > 4 ||
            i.Kind is not ("Player" or "Wall" or "Gem" or "Goal" or "Pine" or "Rock" or "Cube") ||
            i.Script == null || (i.Script != "" && (!ScriptCatalog.Contains(i.Script) || i.Kind is "Player" or "Wall" or "Goal")) ||
            (i.Y != 0 && i.Kind is "Player" or "Wall" or "Goal" or "Gem") || (i.Kind == "Player" && i.Scale != 1)) ||
            Items.Select(i => i.Name).Distinct().Count() != Items.Length ||
            Items.Count(i => i.Kind == "Player") != 1 || Total < 1 ||
            Items.Count(i => i.Kind == "Goal") != 1)
            throw new InvalidDataException("Cube Run 场景格式错误");
        foreach (var a in Items)
            foreach (var b in Items)
            {
                if (a.Kind is "Pine" or "Rock" or "Cube" || b.Kind is "Pine" or "Rock" or "Cube") continue;
                var d = Vector2.Abs(a.Position - b.Position);
                if (a != b && Math.Max(d.X, d.Y) < .575f * (a.Scale + b.Scale))
                    throw new InvalidDataException($"{a.Name} 和 {b.Name} 太近，请移开");
            }
    }

    public void Save(string file)
    {
        Validate();
        File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(file + ".tmp", file, true);
    }
}
