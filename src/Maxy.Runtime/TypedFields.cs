using System.Globalization;
using System.Numerics;

namespace Maxy.Runtime;

// Float members retain the original Components representation and Playback.Catalog API.
public enum FieldKind { Bool, Int, String, Enum, Vector2, Vector3, Vector4 }

public sealed record TypedField(string Name, string Title, string Unit, FieldKind Kind, string Default, string[] Choices)
{
    static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    internal static bool Supported(Type type) => type == typeof(bool) || type == typeof(int) || type == typeof(string) ||
        type.IsEnum || type == typeof(Vector2) || type == typeof(Vector3) || type == typeof(Vector4);

    internal static TypedField Create(string name, string title, string unit, Type type, object? initial)
    {
        var (kind, value) = initial switch
        {
            bool b => (FieldKind.Bool, b ? "true" : "false"),
            int n => (FieldKind.Int, n.ToString(Invariant)),
            null when type == typeof(string) => (FieldKind.String, ""),
            string s => (FieldKind.String, s),
            Enum e => (FieldKind.Enum, e.ToString()),
            Vector2 v => (FieldKind.Vector2, FormattableString.Invariant($"{v.X:R},{v.Y:R}")),
            Vector3 v => (FieldKind.Vector3, FormattableString.Invariant($"{v.X:R},{v.Y:R},{v.Z:R}")),
            Vector4 v => (FieldKind.Vector4, FormattableString.Invariant($"{v.X:R},{v.Y:R},{v.Z:R},{v.W:R}")),
            _ => throw new NotSupportedException($"不支持的字段类型 {type.Name}")
        };
        var info = new TypedField(name, title, unit, kind, value, type.IsEnum ? Enum.GetNames(type) : []);
        if (!info.IsValid(value)) throw new InvalidDataException($"无效的字段默认值 {name} = {value}");
        return info;
    }

    public bool IsValid(string value)
    {
        if (value == null) return false;
        return Kind switch
        {
            FieldKind.Bool => bool.TryParse(value, out _),
            FieldKind.Int => int.TryParse(value, NumberStyles.Integer, Invariant, out _),
            FieldKind.String => true,
            FieldKind.Enum => Choices.Contains(value, StringComparer.Ordinal),
            FieldKind.Vector2 or FieldKind.Vector3 or FieldKind.Vector4 => ParseVector(value, out _),
            _ => false
        };
    }

    bool ParseVector(string text, out object? result)
    {
        result = null;
        int count = Kind == FieldKind.Vector2 ? 2 : Kind == FieldKind.Vector3 ? 3 : 4;
        Span<Range> ranges = stackalloc Range[5];
        Span<float> values = stackalloc float[4];
        if (text.AsSpan().Split(ranges, ',') != count) return false;
        for (int i = 0; i < count; i++)
            if (!float.TryParse(text.AsSpan(ranges[i]), NumberStyles.Float, Invariant, out values[i]) ||
                !float.IsFinite(values[i])) return false;
        result = count switch
        {
            2 => new Vector2(values[..2]),
            3 => new Vector3(values[..3]),
            _ => new Vector4(values)
        };
        return true;
    }

    internal object Parse(string value, Type type) => Kind switch
    {
        FieldKind.Bool => bool.Parse(value),
        FieldKind.Int => int.Parse(value, NumberStyles.Integer, Invariant),
        FieldKind.String => value,
        FieldKind.Enum when IsValid(value) => Enum.Parse(type, value),
        FieldKind.Vector2 or FieldKind.Vector3 or FieldKind.Vector4 when ParseVector(value, out var v) => v!,
        _ => throw new InvalidDataException($"无效字段 {Name}")
    };
}

public partial record Node
{
    public Dictionary<string, Dictionary<string, string>> TypedComponents { get; init => field = value ?? new(); } = new();

    public string TypedValue(string component, TypedField field) =>
        TypedComponents.GetValueOrDefault(component)?.GetValueOrDefault(field.Name) ?? field.Default;

    public Node WithTypedValue(string component, string field, string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (!Components.ContainsKey(component)) throw new ArgumentException($"未挂载组件 {component}");
        var fields = TypedComponents.TryGetValue(component, out var current)
            ? new Dictionary<string, string>(current) : new(StringComparer.Ordinal);
        fields[field] = value;
        return this with { TypedComponents = new(TypedComponents) { [component] = fields } };
    }

    internal bool HasValidTypedStorage() => TypedComponents.All(pair => Components.ContainsKey(pair.Key) &&
        pair.Value != null && pair.Value.All(field => !string.IsNullOrWhiteSpace(field.Key) && field.Value != null));

    public Dictionary<string, Dictionary<string, string>> CopyTypedComponents() =>
        TypedComponents.ToDictionary(pair => pair.Key, pair => new Dictionary<string, string>(pair.Value));
}

public sealed partial class BehaviourRegistry
{
    internal sealed record TypedBinding(TypedField Info, Action<Behaviour, string> Set);

    /// <summary>Register a non-float member immediately after Add. Generated and manual providers use the same API.</summary>
    public void AddTyped<T, TValue>(string component, string name, string title, string unit, TValue initial, Action<T, TValue> set)
        where T : Behaviour
    {
        if (sealedRegistry) throw new InvalidOperationException("组件注册已结束");
        if (!Entries.TryGetValue(component, out var entry)) throw new ArgumentException("请先注册组件", nameof(component));
        ArgumentNullException.ThrowIfNull(set);
        if (!TypedField.Supported(typeof(TValue))) throw new ArgumentException($"不支持的字段类型 {typeof(TValue).Name}");
        Bind(entry, name, title, unit, typeof(TValue), initial, (target, value) => set((T)target, (TValue)value!));
    }

    static void Bind(Entry entry, string name, string title, string unit, Type type, object? initial, Action<Behaviour, object?> set)
    {
        if (string.IsNullOrWhiteSpace(name) || entry.Fields.ContainsKey(name) || entry.Typed.ContainsKey(name))
            throw new InvalidDataException($"重复或空字段名 {name}");
        var info = TypedField.Create(name, title, unit, type, initial);
        entry.Typed.Add(name, new(info, (target, value) => set(target, info.Parse(value, type))));
    }
}

public static partial class Playback
{
    /// <summary>Return a detached metadata snapshot. No plugin type or setter escapes the module lifetime.</summary>
    public static IReadOnlyDictionary<string, TypedField> TypedFields(IGameModule module, string component)
    {
        if (!Registry(module).Entries.TryGetValue(component, out var entry)) return new Dictionary<string, TypedField>();
        return entry.Typed.ToDictionary(pair => pair.Key, pair =>
            pair.Value.Info with { Choices = [.. pair.Value.Info.Choices] });
    }
}
