using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Maxy.Rendering;

namespace Maxy.Runtime;

public interface IGameModule : IDisposable
{
    Prefab[] Prefabs { get; }
    string[] Scripts { get; }
    void Validate(Document scene);
    IPlaySession Start(Document scene);
    List<Vertex> Build(Document scene, IPlaySession? game, float time, bool preview);
}
public interface IPlaySession : IDisposable
{
    void Step(Vector2 input);
    string Hud { get; }
    string Hint { get; }
    string? Result { get; }
}

public record Prefab(string Kind, string Title, float Height, float Extent, bool Unique = false, bool Grounded = false, bool FixedSize = false, bool Scriptable = true, string Tint = "9FAFFD");
public record Node(string Name, string Kind, float X = 0, float Z = 0, float Y = 0, float Yaw = 0, float Scale = 1, string Script = "", float Pitch = 0, float Roll = 0, float ScaleY = 1, float ScaleZ = 1)
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid? Parent { get; init; }
    public Dictionary<string, Dictionary<string, float>> Components { get; init; } = new();
    [JsonIgnore] public Vector2 Position => new(X, Z);
    [JsonIgnore] public Vector3 Translation => new(X, Y, Z);
    [JsonIgnore] public Quaternion Rotation => Quaternion.CreateFromYawPitchRoll(Yaw * MathF.PI / 180, Pitch * MathF.PI / 180, Roll * MathF.PI / 180);
    [JsonIgnore] public Vector3 Scaling => new(Scale, Scale * ScaleY, Scale * ScaleZ);
    [JsonIgnore] public Matrix4x4 Local => Matrix4x4.CreateScale(Scaling) * Matrix4x4.CreateFromQuaternion(Rotation) * Matrix4x4.CreateTranslation(Translation);
}
public record Document(Node[] Items, float Speed = 5)
{
    public Matrix4x4 Matrix(Node node)
    {
        var m = node.Local;
        for (int i = 0; node.Parent is Guid parent; i++)
        {
            if (i >= Items.Length) throw new InvalidDataException("层级循环");
            node = Items.FirstOrDefault(a => a.Id == parent) ?? throw new InvalidDataException("父对象不存在");
            m *= node.Local;
        }
        return m;
    }

    public void Validate()
    {
        if (Items == null || Items.Length > 2048 || Items.Any(n => n == null || n.Id == Guid.Empty || string.IsNullOrWhiteSpace(n.Kind) || string.IsNullOrWhiteSpace(n.Name) || n.Components == null || n.Components.Values.Any(fields => fields == null || fields.Values.Any(v => !float.IsFinite(v))) || n.Script == null ||
           !float.IsFinite(n.X + n.Y + n.Z + n.Pitch + n.Yaw + n.Roll + n.Scale + n.ScaleY + n.ScaleZ) || n.Scale <= 0 || n.ScaleY <= 0 || n.ScaleZ <= 0) ||
           Items.Select(a => a.Id).Distinct().Count() != Items.Length || !float.IsFinite(Speed)) throw new InvalidDataException("无效的场景对象或重复 ID");
        foreach (var n in Items) if (n.Parent != null) _ = Matrix(n);
    }
    internal static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    public static Document Load(string path)
    {
        var doc = JsonSerializer.Deserialize<Document>(File.ReadAllText(path), Json) ?? throw new InvalidDataException("场景为空");
        doc.Validate(); return doc;
    }
    public void Save(string path)
    {
        Validate(); var temp = path + "." + Guid.NewGuid() + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, Json)); File.Move(temp, path, true);
    }
}
