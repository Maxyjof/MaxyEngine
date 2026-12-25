using System.Numerics;
using System.Reflection;
using Maxy.Rendering;

namespace Maxy.Runtime;

/// <summary>Project behaviours use local transforms. Public read/write float properties appear in the inspector.</summary>
public abstract class Behaviour : Component { }

public sealed class Bob : Behaviour
{
    public float Speed { get; set; } = 2f;
    public float Amplitude { get; set; } = .25f;
    private float time;
    private float baseY;
    public override void Start() => baseY = Transform.Position.Y;
    public override void Update(float deltaSeconds)
    {
        time += deltaSeconds;
        Transform.Position = Transform.Position with { Y = baseY + Amplitude * MathF.Sin(time * Speed) };
    }
}

public sealed class Spin : Behaviour
{
    public float Speed { get; set; } = 45f;
    public override void Update(float deltaSeconds)
        => Transform.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, Speed * deltaSeconds * MathF.PI / 180) * Transform.Rotation;
}

public sealed class Pulse : Behaviour
{
    public float Speed { get; set; } = 2f;
    public float Amplitude { get; set; } = .15f;
    private float time;
    private Vector3 initial;
    public override void Start() => initial = Transform.Scale;
    public override void Update(float deltaSeconds)
    {
        time += deltaSeconds;
        Transform.Scale = initial * MathF.Max(.001f, 1f + Amplitude * MathF.Sin(time * Speed));
    }
}

public static class Playback
{
    // Never retain project Types in static state. GameProject unloads a collectible assembly.
    private static Dictionary<string, Type> Discover(IGameModule module)
    {
        var types = new Dictionary<string, Type>(StringComparer.Ordinal);
        foreach (var assembly in new[] { typeof(Behaviour).Assembly, module.GetType().Assembly }.Distinct())
        foreach (var type in assembly.GetExportedTypes())
        {
            if (!type.IsSubclassOf(typeof(Behaviour)) || type.IsAbstract || type.ContainsGenericParameters ||
                type.GetConstructor(Type.EmptyTypes) == null) continue;
            if (!types.TryAdd(type.Name, type))
                throw new InvalidDataException($"多个组件使用了名称 {type.Name}");
        }
        return types;
    }

    private static IEnumerable<PropertyInfo> Fields(Type type) => type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p.PropertyType == typeof(float) && p.GetMethod?.IsPublic == true &&
                    p.SetMethod?.IsPublic == true && p.GetIndexParameters().Length == 0);

    public static Dictionary<string, Dictionary<string, float>> Catalog(IGameModule module)
    {
        var result = new Dictionary<string, Dictionary<string, float>>(StringComparer.Ordinal);
        foreach (var (name, type) in Discover(module))
        {
            var defaults = Activator.CreateInstance(type)!;
            result[name] = Fields(type).ToDictionary(p => p.Name, p => (float)p.GetValue(defaults)!);
        }
        return result;
    }

    private static Behaviour Instantiate(Node node, string name, Dictionary<string, float> settings,
        Dictionary<string, Type> types)
    {
        if (!types.TryGetValue(name, out var type) || settings == null)
            throw new InvalidDataException($"{node.Name} 缺少有效组件 {name}");
        var fields = Fields(type).ToDictionary(p => p.Name);
        var component = (Behaviour)Activator.CreateInstance(type)!;
        foreach (var (key, value) in settings)
        {
            if (!fields.TryGetValue(key, out var property) || !float.IsFinite(value))
                throw new InvalidDataException($"{node.Name} 无效参数 {name}.{key}");
            property.SetValue(component, value);
        }
        return component;
    }

    public static void ValidateComponents(IGameModule module, Document scene)
    {
        if (!scene.Items.Any(n => n.Components.Count != 0)) return;
        var types = Discover(module);
        foreach (var node in scene.Items.Where(n => n.Components.Count != 0))
        {
            if (!module.Prefabs.Any(p => p.Kind == node.Kind && p.Scriptable))
                throw new InvalidDataException($"{node.Name} 不支持附加组件");
            foreach (var (name, settings) in node.Components)
                _ = Instantiate(node, name, settings, types);
        }
    }

    public static IPlaySession Start(IGameModule module, Document scene)
    {
        scene.Validate();
        module.Validate(scene);
        var copy = new Document(scene.Items.Select(n => n with
        {
            Components = n.Components.ToDictionary(c => c.Key, c => c.Value == null
                ? throw new InvalidDataException($"{n.Name} 缺少组件参数 {c.Key}")
                : new Dictionary<string, float>(c.Value))
        }).ToArray(), scene.Speed);
        if (!copy.Items.Any(n => n.Components.Count > 0))
            return module.Start(copy);
        var world = new World();
        try
        {
            var types = Discover(module);
            var targets = new List<(int Index, Transform Transform)>();
            foreach (var node in copy.Items)
            {
                var transform = world.CreateEntity(node.Name, node.Id).Transform;
                transform.Position = node.Translation;
                transform.Rotation = node.Rotation;
                transform.Scale = node.Scaling;
            }
            for (int i = 0; i < copy.Items.Length; i++)
            {
                var node = copy.Items[i];
                var entity = world.Find(node.Id)!;
                if (node.Parent is Guid parent) entity.Transform.Parent = world.Find(parent)!.Transform;
                if (node.Components.Count == 0) continue;
                if (!module.Prefabs.Any(p => p.Kind == node.Kind && p.Scriptable))
                    throw new InvalidDataException($"{node.Name} 不支持附加组件");
                foreach (var (name, settings) in node.Components)
                    entity.AddComponent(Instantiate(node, name, settings, types));
                targets.Add((i, entity.Transform));
            }
            return new Session(module.Start(copy), world, copy with { Items = [.. copy.Items] }, targets);
        }
        catch { world.Dispose(); throw; }
    }

    public static List<Vertex> Build(IGameModule module, Document scene, IPlaySession? game, float time)
        => game is Session s ? module.Build(s.Visuals, s.Inner, time, false) : module.Build(scene, game, time, false);

    private sealed class Session(IPlaySession inner, World world, Document visuals, List<(int Index, Transform Transform)> targets)
        : IPlaySession
    {
        internal IPlaySession Inner { get; } = inner;
        internal Document Visuals { get; } = visuals;
        public string Hint => Inner.Hint;
        public string Hud => Inner.Hud;
        public string? Result => Inner.Result;
        private bool disposed;

        public void Step(Vector2 input)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (Result != null) return;
            Inner.Step(input);
            world.Tick(1f / 60);
            foreach (var (index, transform) in targets)
                Visuals.Items[index] = Pose(Visuals.Items[index], transform);
        }

        // Inverse of Node.Rotation's yaw (Y), pitch (X), roll (Z) convention.
        private static Node Pose(Node source, Transform transform)
        {
            var p = transform.Position;
            var s = transform.Scale;
            var m = Matrix4x4.CreateFromQuaternion(transform.Rotation);
            float cosPitch = float.Hypot(m.M31, m.M33);
            const float degrees = 180 / MathF.PI;
            if (s.X <= 0 || s.Y <= 0 || s.Z <= 0)
                throw new InvalidOperationException($"{source.Name} 组件缩放必须为正");
            return source with
            {
                X = p.X, Y = p.Y, Z = p.Z,
                Pitch = MathF.Atan2(-m.M32, cosPitch) * degrees,
                Yaw = (cosPitch < 1e-5f ? MathF.Atan2(-m.M13, m.M11) : MathF.Atan2(m.M31, m.M33)) * degrees,
                Roll = cosPitch < 1e-5f ? 0 : MathF.Atan2(m.M12, m.M22) * degrees,
                Scale = s.X, ScaleY = s.Y / s.X, ScaleZ = s.Z / s.X
            };
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            try { world.Dispose(); }
            finally { Inner.Dispose(); }
        }
    }
}
