using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CubeRun;

public record Item(string Name, string Kind, float X, float Z)
{
    [JsonIgnore] public Vector2 Position => new(X,Z);
}

public record Scene(float Speed, Item[] Items)
{
    public static Scene Load(string file)
    {
        var scene = JsonSerializer.Deserialize<Scene>(File.ReadAllText(file))
            ?? throw new InvalidDataException("Empty scene");
        scene.Validate();
        return scene;
    }

    public void Validate()
    {
        if (Speed is < 1 or > 12 || Items is not {Length:8} ||
            Items.Any(i=>i == null || string.IsNullOrWhiteSpace(i.Name) || Math.Abs(i.X)>6.4 || Math.Abs(i.Z)>4.4) ||
            Items.Select(i=>i.Name).Distinct().Count()!=8 ||
            Items.Count(i=>i.Kind=="Player")!=1 || Items.Count(i=>i.Kind=="Gem")!=3 ||
            Items.Count(i=>i.Kind=="Wall")!=3 || Items.Count(i=>i.Kind=="Goal")!=1)
            throw new InvalidDataException("Cube Run 场景格式错误");
        foreach (var a in Items)
        foreach (var b in Items)
            {
            var d=Vector2.Abs(a.Position-b.Position);
            if (a!=b && Math.Max(d.X,d.Y)<1.15f)
                throw new InvalidDataException($"{a.Name} 和 {b.Name} 太近，请移开");
        }
    }

    public void Save(string file)
    {
        Validate();
        File.WriteAllText(file+".tmp",JsonSerializer.Serialize(this,new JsonSerializerOptions {WriteIndented=true}));
        File.Move(file+".tmp",file,true);
    }
}
