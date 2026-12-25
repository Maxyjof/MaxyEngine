using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Maxy.Rendering;

namespace Maxy.Runtime;

/// <summary>Project behaviours use local transforms. Public read/write float properties appear in the inspector.</summary>
public abstract class Behaviour : Component { }

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Property)]
public sealed class InspectorLabelAttribute(string title, string unit = "") : Attribute
{
    public string Title { get; } = title;
    public string Unit { get; } = unit;
}

/// <summary>Opt in to explicit registration to avoid scanning an assembly or invoking reflected setters.</summary>
public interface IBehaviourProvider
{
    void Register(BehaviourRegistry registry);
}

public sealed record BehaviourField<T>(string Name, string Title, string Unit, float Default, Action<T, float> Set)
    where T : Behaviour;

public sealed class BehaviourRegistry
{
    internal sealed record Field(string Title, string Unit, float Default, Action<Behaviour, float> Set);
    internal sealed record Entry(string Title, Func<Behaviour> Factory, Dictionary<string, Field> Fields);
    internal readonly Dictionary<string, Entry> Entries = new(StringComparer.Ordinal);
    private bool sealedRegistry;
    internal BehaviourRegistry() { }

    /// <summary>Use stable keys for scene files. The factory must return a fresh instance each time.</summary>
    public void Add<T>(string key, string title, Func<T> factory, params BehaviourField<T>[] fields) where T : Behaviour
    {
        ArgumentNullException.ThrowIfNull(factory);
        var map = new Dictionary<string, Field>(StringComparer.Ordinal);
        foreach (var f in fields)
        {
            ArgumentNullException.ThrowIfNull(f.Set);
            map.Add(f.Name, new(f.Title, f.Unit, f.Default, (instance, value) => f.Set((T)instance, value)));
        }
        Store(key, new(title, factory, map));
    }

    private void Store(string key, Entry entry)
    {
        if (sealedRegistry) throw new InvalidOperationException("组件注册已结束");
        if (string.IsNullOrWhiteSpace(key) || entry.Fields.Any(f => string.IsNullOrWhiteSpace(f.Key) || !float.IsFinite(f.Value.Default)))
            throw new InvalidDataException($"组件名称或默认值无效 {key}");
        if (!Entries.TryAdd(key, entry))
            throw new InvalidDataException($"多个组件使用了名称 {key}");
    }

    internal static BehaviourRegistry Create(IGameModule module)
    {
        var registry = new BehaviourRegistry();
        if (module is IBehaviourProvider provider) provider.Register(registry);
        else if (RuntimeFeature.IsDynamicCodeSupported) registry.Discover(module.GetType().Assembly);
        else throw new NotSupportedException("Native AOT 模块需显式注册 IBehaviourProvider");
        registry.sealedRegistry = true;
        return registry;
    }

    private void Discover(Assembly assembly)
    {
        foreach (var type in assembly.GetExportedTypes())
        {
            if (!type.IsSubclassOf(typeof(Behaviour)) || type.IsAbstract || type.ContainsGenericParameters ||
                type.GetConstructor(Type.EmptyTypes) == null) continue;
            Behaviour CreateInstance() => (Behaviour)Activator.CreateInstance(type)!;
            var prototype = CreateInstance();
            var fields = new Dictionary<string, Field>(StringComparer.Ordinal);
            foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (p.PropertyType != typeof(float) || p.GetMethod?.IsPublic != true ||
                    p.SetMethod?.IsPublic != true || p.GetIndexParameters().Length != 0) continue;
                var meta = p.GetCustomAttribute<InspectorLabelAttribute>();
                fields.Add(p.Name, new(meta?.Title ?? p.Name, meta?.Unit ?? "", (float)p.GetValue(prototype)!,
                    (component, value) => p.SetValue(component, value)));
            }
            Store(type.Name, new(type.GetCustomAttribute<InspectorLabelAttribute>()?.Title ?? type.Name, CreateInstance, fields));
        }
    }
}

public static class Playback
{
    // Do not retain collectible project assemblies after the owning project is released.
    private static readonly ConditionalWeakTable<IGameModule, Lazy<BehaviourRegistry>> Cache = new();
    private static BehaviourRegistry Registry(IGameModule module)
        => Cache.GetValue(module, static m => new(() => BehaviourRegistry.Create(m))).Value;

    public static string Title(IGameModule module, string component, string? field = null)
    {
        if (!Registry(module).Entries.TryGetValue(component, out var entry)) return field ?? component;
        if (field == null) return entry.Title;
        return entry.Fields.GetValueOrDefault(field)?.Title ?? field;
    }

    public static string Unit(IGameModule module, string component, string field)
        => Registry(module).Entries.GetValueOrDefault(component)?.Fields.GetValueOrDefault(field)?.Unit ?? "";

    public static Dictionary<string, Dictionary<string, float>> Catalog(IGameModule module)
        => Registry(module).Entries.ToDictionary(c => c.Key, c => c.Value.Fields.ToDictionary(p => p.Key, p => p.Value.Default));

    public static void ValidateComponents(IGameModule module, Document scene)
    {
        foreach (var node in scene.Items)
        {
            if (node.DisabledComponents == null || !node.DisabledComponents.IsSubsetOf(node.Components.Keys))
                throw new InvalidDataException($"{node.Name} 有未挂载的禁用组件");
            if (node.Components.Count == 0) continue;
            if (!module.Prefabs.Any(p => p.Kind == node.Kind && p.Scriptable))
                throw new InvalidDataException($"{node.Name} 不支持附加组件");
            foreach (var (name, settings) in node.Components)
            {
                if (!Registry(module).Entries.TryGetValue(name, out var entry) || settings == null)
                    throw new InvalidDataException($"{node.Name} 缺少有效组件 {name}");
                foreach (var (key, value) in settings)
                    if (!entry.Fields.ContainsKey(key) || !float.IsFinite(value))
                        throw new InvalidDataException($"{node.Name} 无效参数 {name}.{key}");
            }
        }
    }

    public static IPlaySession Start(IGameModule module, Document scene)
    {
        scene.Validate();
        ValidateComponents(module, scene);
        var copy = new Document(scene.Items.Select(n => n with
        {
            Parameters = new(n.Parameters),
            DisabledComponents = new(n.DisabledComponents),
            Components = n.Components.ToDictionary(c => c.Key, c => new Dictionary<string, float>(c.Value))
        }).ToArray());
        module.Validate(copy);
        if (!copy.Items.Any(n => n.Components.Count > 0))
            return module.Start(copy);
        var world = new World();
        try
        {
            var entries = Registry(module).Entries;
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
                foreach (var (name, settings) in node.Components)
                {
                    var entry = entries[name];
                    var behaviour = entry.Factory();
                    behaviour.Enabled = !node.DisabledComponents.Contains(name);
                    foreach (var (key, field) in entry.Fields)
                        field.Set(behaviour, settings.GetValueOrDefault(key, field.Default));
                    entity.AddComponent(behaviour);
                }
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
                X = p.X,
                Y = p.Y,
                Z = p.Z,
                Pitch = MathF.Atan2(-m.M32, cosPitch) * degrees,
                Yaw = (cosPitch < 1e-5f ? MathF.Atan2(-m.M13, m.M11) : MathF.Atan2(m.M31, m.M33)) * degrees,
                Roll = cosPitch < 1e-5f ? 0 : MathF.Atan2(m.M12, m.M22) * degrees,
                Scale = s.X,
                ScaleY = s.Y / s.X,
                ScaleZ = s.Z / s.X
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
