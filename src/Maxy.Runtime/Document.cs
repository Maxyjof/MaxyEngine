using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Maxy.Rendering;

namespace Maxy.Runtime;

public interface IGameModule : IDisposable
{
    bool SupportsActivation => false;
    bool SupportsNetworkObjects => false;
    bool CanNetwork(Document scene, Node node) => SupportsNetworkObjects;
    Prefab[] Prefabs { get; }
    string[] Scripts { get; }
    ObjectField[] Fields(Document scene, Node node) => [];
    void Validate(Document scene);
    IPlaySession Start(Document scene);
    List<Vertex> Build(Document scene, IPlaySession? game, float time, bool preview);
}
/// <summary>Optional runtime geometry for accurate scene selection, excluding background and other objects.</summary>
public interface ISceneGeometry
{
    Vertex[] WorldVertices(Document scene, IPlaySession? game, float time, int index);
}

public interface IPlaySession : IDisposable
{
    void Step(Vector2 input);
    string Hud { get; }
    string Hint { get; }
    string? Result { get; }
}

/// <summary>Project-owned scalar controls. Only the module defines their target and meaning.</summary>
public sealed record ObjectField(string Group, string Key, string Label, float Default, float Min, float Max, string Unit = "")
{
    public string Tooltip { get; init; } = "";
    public float Read(Node node)
    {
        var value = node.Parameters.GetValueOrDefault(Key, Default);
        if (!float.IsFinite(value) || value < Min || value > Max) throw new InvalidDataException($"{node.Name} 的{Label}须在 {Min} 到 {Max} 之间");
        return value;
    }
    public Node Write(Node node, float value)
    {
        var updated = node with { Parameters = new(node.Parameters) { [Key] = value } };
        _ = Read(updated);
        return updated;
    }
}

public record Prefab(string Kind, string Title, float Height, float Extent, bool Unique = false, bool Grounded = false, bool FixedSize = false, bool Scriptable = true, string Tint = "9FAFFD")
{
    public string? EditorIcon { get; init; }
    public bool RootOnly { get; init; } = Grounded;
    public float MinScale { get; init; } = Grounded ? .5f : .05f;
    public float MaxScale { get; init; } = Grounded ? 2f : 10f;
}
public partial record Node(string Name, string Kind, float X = 0, float Z = 0, float Y = 0, float Yaw = 0, float Scale = 1, string Script = "", float Pitch = 0, float Roll = 0, float ScaleY = 1, float ScaleZ = 1)
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid? Parent { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Inactive { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? EditorIcon { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SnapshotSource { get; init; }
    public Dictionary<string, Dictionary<string, float>> Components { get; init => field = value ?? new(); } = new();
    public Dictionary<string, float> Parameters { get; init => field = value ?? new(); } = new();
    public HashSet<string> DisabledComponents { get; init => field = value ?? new(); } = new();
    [JsonIgnore] public Vector2 Position => new(X, Z);
    [JsonIgnore] public Vector3 Translation => new(X, Y, Z);
    [JsonIgnore] public Quaternion Rotation => Quaternion.CreateFromYawPitchRoll(Yaw * MathF.PI / 180, Pitch * MathF.PI / 180, Roll * MathF.PI / 180);
    [JsonIgnore] public Vector3 Scaling => new(Scale, Scale * ScaleY, Scale * ScaleZ);
    [JsonIgnore] public Matrix4x4 Local => Matrix4x4.CreateScale(Scaling) * Matrix4x4.CreateFromQuaternion(Rotation) * Matrix4x4.CreateTranslation(Translation);
}
public record Document(Node[] Items)
{
    // Includes descendants without changing their local switches.
    public IReadOnlySet<Guid> InactiveIds()
    {
        if (!Array.Exists(Items, n => n.Inactive)) return System.Collections.Frozen.FrozenSet<Guid>.Empty;
        var children = Items.ToLookup(n => n.Parent);
        var pending = new Stack<Guid>(Items.Where(n => n.Inactive).Select(n => n.Id));
        var result = new HashSet<Guid>();
        while (pending.TryPop(out var id))
            if (result.Add(id)) foreach (var child in children[id]) pending.Push(child.Id);
        return result;
    }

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
        if (Items == null || Items.Length > 2048 || Items.Any(n => n == null || n.Id == Guid.Empty || string.IsNullOrWhiteSpace(n.Kind) || string.IsNullOrWhiteSpace(n.Name) || n.Parameters == null || n.Parameters.Values.Any(v => !float.IsFinite(v)) || n.DisabledComponents == null || n.Components == null || n.DisabledComponents.Any(key => string.IsNullOrEmpty(key) || !n.Components.ContainsKey(key)) || n.Components.Values.Any(fields => fields == null || fields.Values.Any(v => !float.IsFinite(v))) || !n.HasValidTypedStorage() || n.Script == null ||
           !float.IsFinite(n.X + n.Y + n.Z + n.Pitch + n.Yaw + n.Roll + n.Scale + n.ScaleY + n.ScaleZ) || n.Scale <= 0 || n.ScaleY <= 0 || n.ScaleZ <= 0) ||
           Items.Select(a => a.Id).Distinct().Count() != Items.Length) throw new InvalidDataException("无效的场景对象或重复 ID");
        // Visit each parent chain once. A deep hierarchy should not cause a recursive stack overflow.
        var index = Items.ToDictionary(n => n.Id);
        var visited = new HashSet<Guid>();
        var path = new HashSet<Guid>();
        foreach (var n in Items)
        {
            n.Network?.Validate(n);
            if (visited.Contains(n.Id)) continue;
            path.Clear();
            var current = n;
            while (!visited.Contains(current.Id))
            {
                if (!path.Add(current.Id)) throw new InvalidDataException("层级循环");
                if (current.Parent is not Guid parent) break;
                if (!index.TryGetValue(parent, out current)) throw new InvalidDataException("父对象不存在");
            }
            visited.UnionWith(path);
        }
    }
    internal static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly ProjectJson Codec = new(new JsonSerializerOptions(Json));
    public static Document Load(string path, IGameModule? module = null)
    {
        using var source = File.OpenRead(path);
        return Load(source, module);
    }
    public static Document Load(Stream source, IGameModule? module = null)
    {
        var doc = JsonSerializer.Deserialize(source, Codec.Document) ?? throw new InvalidDataException("场景为空");
        doc.Validate();
        if (module != null) doc.ValidateFields(module);
        return doc;
    }
    public static async Task<Document> LoadAsync(Stream source, CancellationToken cancellation)
    {
        var doc = await JsonSerializer.DeserializeAsync(source, Codec.Document, cancellation).ConfigureAwait(false)
            ?? throw new InvalidDataException("场景为空");
        cancellation.ThrowIfCancellationRequested();
        doc.Validate();
        return doc;
    }
    public void ValidateFields(IGameModule module)
    {
        foreach (var node in Items)
            foreach (var field in module.Fields(this, node))
                _ = field.Read(node);
    }
    public void Save(string path)
    {
        Validate(); var temp = path + "." + Guid.NewGuid() + ".tmp";
        try { File.WriteAllText(temp, JsonSerializer.Serialize(this, Codec.Document)); File.Move(temp, path, true); }
        finally { File.Delete(temp); }
    }
}
