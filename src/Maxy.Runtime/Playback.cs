using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Maxy.Rendering;

namespace Maxy.Runtime;

/// <summary>Project behaviours use local transforms. Public mutable fields and read/write properties of supported types appear in the inspector.</summary>
public abstract class Behaviour : Component { }

/// <summary>Built-in icon key or a project key with an optional vector path in a 20×20 box.</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class EditorIconAttribute(string key, string path = "") : Attribute
{
    public string Key { get; } = key;
    public string Path { get; } = path;
}

public readonly record struct ComponentIcon(string Key, string Path);

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Property | AttributeTargets.Field)]
public sealed class InspectorLabelAttribute(string title, string unit = "") : Attribute
{
    public string Title { get; } = title;
    public string Unit { get; } = unit;
}

/// <summary>Plain-text help displayed when hovering a component or a serialized member.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Field | AttributeTargets.Property)]
public sealed class TooltipAttribute(string text) : Attribute
{
    public string Text { get; } = text;
}

/// <summary>Opt in to explicit registration to avoid scanning an assembly or invoking reflected setters.</summary>
public interface IBehaviourProvider
{
    void Register(BehaviourRegistry registry);
}

public sealed record BehaviourField<T>(string Name, string Title, string Unit, float Default, Action<T, float> Set)
    where T : Behaviour;

public sealed partial class BehaviourRegistry
{
    internal sealed record Field(string Title, string Unit, float Default, Action<Behaviour, float> Set);
    internal sealed record Entry(string Title, Func<Behaviour> Factory, Dictionary<string, Field> Fields, bool DrawsGizmos)
    {
        internal readonly Dictionary<string, TypedBinding> Typed = new(StringComparer.Ordinal);
        internal void ApplyTyped(Behaviour target, Node node, string component)
        {
            foreach (var binding in Typed.Values)
                binding.Set(target, node.TypedValue(component, binding.Info));
        }
    }
    internal readonly Dictionary<string, Entry> Entries = new(StringComparer.Ordinal);
    internal readonly Dictionary<string, ComponentIcon> Icons = new(StringComparer.Ordinal);
    internal readonly Dictionary<(string Component, string? Member), string> Tips = new();

    public void SetTooltip(string component, string? field, string text)
    {
        if (sealedRegistry) throw new InvalidOperationException("组件注册已结束");
        if (!Entries.TryGetValue(component, out var entry) ||
            field != null && !entry.Fields.ContainsKey(field) && !entry.Typed.ContainsKey(field))
            throw new ArgumentException($"未注册的组件或字段 {component}.{field}");
        if (!string.IsNullOrWhiteSpace(text)) Tips[(component, field)] = text.Trim();
    }

    public void SetIcon(string component, string key, string path = "")
    {
        if (sealedRegistry) throw new InvalidOperationException("组件注册已结束");
        if (!Entries.ContainsKey(component)) throw new ArgumentException("请先注册组件", nameof(component));
        if (string.IsNullOrWhiteSpace(key) || key.Length > 64 || path == null || path.Length > 2048)
            throw new ArgumentException("无效的组件图标");
        Icons[component] = new(key, path);
    }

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
        Store(key, new(title, factory, map, typeof(IGizmoDrawer).IsAssignableFrom(typeof(T))));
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
            var entry = new Entry(type.GetCustomAttribute<InspectorLabelAttribute>()?.Title ?? type.Name,
                CreateInstance, new(StringComparer.Ordinal), prototype is IGizmoDrawer);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var owner = type; owner != typeof(Behaviour) && owner != null; owner = owner.BaseType)
            foreach (var member in owner.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                Type valueType;
                Action<Behaviour, object?> set;
                Func<object?> read;
                switch (member)
                {
                    case PropertyInfo p when p.GetMethod?.IsPublic == true && p.SetMethod?.IsPublic == true &&
                        p.GetIndexParameters().Length == 0 && !p.SetMethod.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(IsExternalInit)):
                        valueType = p.PropertyType;
                        set = p.SetValue;
                        read = () => p.GetValue(prototype);
                        break;
                    case FieldInfo f when !f.IsInitOnly && !f.IsDefined(typeof(NonSerializedAttribute)):
                        valueType = f.FieldType;
                        set = f.SetValue;
                        read = () => f.GetValue(prototype);
                        break;
                    default: continue;
                }
                if (valueType != typeof(float) && !TypedField.Supported(valueType) || !seen.Add(member.Name)) continue;
                if (member.GetCustomAttribute<TooltipAttribute>()?.Text is { } help && !string.IsNullOrWhiteSpace(help))
                    Tips[(type.Name, member.Name)] = help.Trim();
                var meta = member.GetCustomAttribute<InspectorLabelAttribute>();
                string title = meta?.Title ?? member.Name, unit = meta?.Unit ?? "";
                if (valueType == typeof(float))
                    entry.Fields.Add(member.Name, new(title, unit, (float)read()!, (c, v) => set(c, v)));
                else Bind(entry, member.Name, title, unit, valueType, read(), set);
            }
            Store(type.Name, entry);
            if (type.GetCustomAttribute<TooltipAttribute>() is { } tip) SetTooltip(type.Name, null, tip.Text);
            if (type.GetCustomAttribute<EditorIconAttribute>() is { } icon)
                SetIcon(type.Name, icon.Key, icon.Path);
        }
    }
}

/// <summary>Optional hook for module-owned state such as input speed and physics bodies.
/// Called on the simulation thread between ticks. Validate changes before mutating state.</summary>
public interface ILiveEditSession : IPlaySession
{
    void ApplyEdit(Document previous, Document next);
}

public static partial class Playback
{
    // Do not retain collectible project assemblies after the owning project is released.
    private static readonly ConditionalWeakTable<IGameModule, Lazy<BehaviourRegistry>> Cache = new();
    private static BehaviourRegistry Registry(IGameModule module)
        => Cache.GetValue(module, static m => new(() => BehaviourRegistry.Create(m))).Value;

    public static ComponentIcon? Icon(IGameModule module, string component)
        => Registry(module).Icons.TryGetValue(component, out var icon) ? icon : null;

    public static string Tooltip(IGameModule module, string component, string? field = null)
        => Registry(module).Tips.GetValueOrDefault((component, field)) ?? "";

    public static string Title(IGameModule module, string component, string? field = null)
    {
        if (!Registry(module).Entries.TryGetValue(component, out var entry)) return field ?? component;
        if (field == null) return entry.Title;
        return entry.Fields.GetValueOrDefault(field)?.Title ?? entry.Typed.GetValueOrDefault(field)?.Info.Title ?? field;
    }

    public static string Unit(IGameModule module, string component, string field)
    {
        if (!Registry(module).Entries.TryGetValue(component, out var entry)) return "";
        return entry.Fields.GetValueOrDefault(field)?.Unit ?? entry.Typed.GetValueOrDefault(field)?.Info.Unit ?? "";
    }

    public static Dictionary<string, Dictionary<string, float>> Catalog(IGameModule module)
        => Registry(module).Entries.ToDictionary(c => c.Key, c => c.Value.Fields.ToDictionary(p => p.Key, p => p.Value.Default));

    public static void ValidateComponents(IGameModule module, Document scene)
    {
        foreach (var node in scene.Items)
        {
            if (node.Inactive && !module.SupportsActivation) throw new InvalidDataException("此模块不支持停用对象");
            if (node.DisabledComponents == null || !node.DisabledComponents.IsSubsetOf(node.Components.Keys))
                throw new InvalidDataException($"{node.Name} 有未挂载的禁用组件");
            if (!node.HasValidTypedStorage()) throw new InvalidDataException($"{node.Name} 含有未挂载组件的字段或空字段");
            if (node.Components.Count == 0) continue;
            if (!module.Prefabs.Any(p => p.Kind == node.Kind && p.Scriptable))
                throw new InvalidDataException($"{node.Name} 不支持附加组件");
            foreach (var (name, settings) in node.Components)
            {
                if (!Registry(module).Entries.TryGetValue(name, out var entry) || settings == null)
                    throw new InvalidDataException($"{node.Name} 缺少有效组件 {name}");
                if (node.TypedComponents.TryGetValue(name, out var typed))
                    foreach (var (key, value) in typed)
                        if (!entry.Typed.TryGetValue(key, out var binding) || !binding.Info.IsValid(value))
                            throw new InvalidDataException($"{node.Name} 无效参数 {name}.{key}");
                foreach (var (key, value) in settings)
                    if (!entry.Fields.ContainsKey(key) || !float.IsFinite(value))
                        throw new InvalidDataException($"{node.Name} 无效参数 {name}.{key}");
            }
        }
    }

    private static Node CloneNode(Node n) => n with
    {
        Parameters = new(n.Parameters),
        DisabledComponents = new(n.DisabledComponents),
        TypedComponents = n.CopyTypedComponents(),
        Components = n.Components.ToDictionary(c => c.Key, c => new Dictionary<string, float>(c.Value))
    };

    private static Document Snapshot(Document scene) => new(scene.Items.Select(CloneNode).ToArray());

    public static IPlaySession Start(IGameModule module, Document scene)
        => Start(module, scene, null);

    /// <summary>Route component messages to a session-local synchronous listener.
    /// For example, Playback.Start(module, scene, e => Console.WriteLine(e.Message)).</summary>
    public static IPlaySession Start(IGameModule module, Document scene, Action<ScriptLog>? logSink)
    {
        scene.Validate();
        ValidateComponents(module, scene);
        var copy = Snapshot(scene);
        module.Validate(copy);
        if (!copy.Items.Any(n => n.Components.Count > 0))
            return module.Start(copy);
        var world = new World(logSink);
        try
        {
            var entries = Registry(module).Entries;
            var targets = new List<(int Index, Transform Transform)>();
            var inactive = copy.InactiveIds();
            var instances = new Dictionary<(Guid Id, string Name), Behaviour>();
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
                    behaviour.Enabled = !inactive.Contains(node.Id) && !node.DisabledComponents.Contains(name);
                    foreach (var (key, field) in entry.Fields)
                        field.Set(behaviour, settings.GetValueOrDefault(key, field.Default));
                    entry.ApplyTyped(behaviour, node, name);
                    entity.AddComponent(behaviour);
                    instances.Add((node.Id, name), behaviour);
                }
                targets.Add((i, entity.Transform));
            }
            return new Session(module.Start(copy), world, copy with { Items = [.. copy.Items] }, targets, instances);
        }
        catch { world.Dispose(); throw; }
    }

    /// <summary>Apply a non-structural edit between ticks. The caller owns the temporary
    /// scene, passes the accepted next document to Build, and discards it on stop.</summary>
    public static void ApplyEdit(IGameModule module, IPlaySession game, Document previous, Document next)
    {
        next.Validate();
        if (previous.Items.Length != next.Items.Length)
            throw new InvalidOperationException("请先停止试玩再增删对象。");
        var inner = game is Session active ? active.Inner : game;
        for (int i = 0; i < next.Items.Length; i++)
        {
            var a = previous.Items[i];
            var b = next.Items[i];
            if (ReferenceEquals(a, b)) continue;
            if (a.Id != b.Id || a.Kind != b.Kind || a.Name != b.Name || a.Parent != b.Parent || a.Script != b.Script ||
                a.Components.Count != b.Components.Count || a.Components.Keys.Any(key => !b.Components.ContainsKey(key)))
                throw new InvalidOperationException("试玩中只能调整变换、参数和组件开关。请先停止试玩再修改结构。");
            if (inner is not ILiveEditSession && (a.Parameters.Count != b.Parameters.Count ||
                a.Parameters.Any(pair => !b.Parameters.TryGetValue(pair.Key, out var value) || pair.Value != value)))
                throw new InvalidOperationException("当前游戏模块不支持实时修改项目参数，请更新游戏模块或停止试玩。");
        }
        ValidateComponents(module, next);
        var draft = Snapshot(next);
        module.Validate(draft);
        if (game is Session session) session.Edit(module, previous, draft);
        else if (inner is ILiveEditSession live) live.ApplyEdit(Snapshot(previous), draft);
    }

    public static (Document Scene, IPlaySession? Game) VisualState(Document scene, IPlaySession? game)
        => game is Session s ? (s.Visuals, s.Inner) : (scene, game);

    public static List<Vertex> Build(IGameModule module, Document scene, IPlaySession? game, float time)
        => game is Session s ? module.Build(s.Visuals, s.Inner, time, false) : module.Build(scene, game, time, false);

    private sealed class Session(IPlaySession inner, World world, Document visuals, List<(int Index, Transform Transform)> targets,
        Dictionary<(Guid Id, string Name), Behaviour> instances)
        : IPlaySession
    {
        internal IPlaySession Inner { get; } = inner;
        internal Behaviour? GizmoInstance(Guid id, string name) => instances.GetValueOrDefault((id, name));
        internal Document Visuals { get; } = visuals;
        public string Hint => Inner.Hint;
        public string Hud => Inner.Hud;
        public string? Result => Inner.Result;
        private bool disposed;

        public void Edit(IGameModule module, Document previous, Document next)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            var fields = Registry(module).Entries;
            var inactive = next.InactiveIds();
            var priorInactive = previous.InactiveIds();
            var rollback = new Stack<Action>();
            try
            {
                for (int i = 0; i < next.Items.Length; i++)
                {
                    var before = previous.Items[i];
                    var node = next.Items[i];
                    var entity = world.Find(node.Id) ?? throw new InvalidOperationException("对象已从运行时移除");
                    foreach (var (name, settings) in node.Components)
                    {
                        var instance = instances[(node.Id, name)];
                        if (!instance.IsAttached) throw new InvalidOperationException($"组件 {name} 已移除");
                        foreach (var (key, field) in fields[name].Fields)
                        {
                            var oldValue = before.Components[name].GetValueOrDefault(key, field.Default);
                            var value = settings.GetValueOrDefault(key, field.Default);
                            if (value == oldValue) continue;
                            rollback.Push(() => field.Set(instance, oldValue));
                            field.Set(instance, value);
                        }
                        foreach (var field in fields[name].Typed.Values)
                        {
                            var oldValue = before.TypedValue(name, field.Info);
                            var value = node.TypedValue(name, field.Info);
                            if (value == oldValue) continue;
                            rollback.Push(() => field.Set(instance, oldValue));
                            field.Set(instance, value);
                        }
                        var effective = !inactive.Contains(node.Id) && !node.DisabledComponents.Contains(name);
                        if (effective == (!priorInactive.Contains(node.Id) && !before.DisabledComponents.Contains(name))) continue;
                        var enabled = instance.Enabled;
                        rollback.Push(() => instance.Enabled = enabled);
                        instance.Enabled = effective;
                    }

                    // A field edit must not rewind transforms that a running script has animated.
                    var t = entity.Transform;
                    var position = t.Position;
                    var rotation = t.Rotation;
                    var scale = t.Scale;
                    if (before.Local == node.Local) continue;
                    rollback.Push(() => { t.Position = position; t.Rotation = rotation; t.Scale = scale; });
                    t.Position = new(before.X == node.X ? position.X : node.X,
                        before.Y == node.Y ? position.Y : node.Y, before.Z == node.Z ? position.Z : node.Z);
                    if (before.Rotation != node.Rotation) t.Rotation = node.Rotation;
                    if (before.Scaling != node.Scaling) t.Scale = node.Scaling;
                }
                if (Inner is ILiveEditSession live) live.ApplyEdit(Snapshot(previous), next);
            }
            catch
            {
                while (rollback.TryPop(out var undo)) undo();
                throw;
            }
            Array.Copy(next.Items, Visuals.Items, next.Items.Length);
            foreach (var (index, transform) in targets)
                Visuals.Items[index] = Pose(Visuals.Items[index], transform);
        }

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
