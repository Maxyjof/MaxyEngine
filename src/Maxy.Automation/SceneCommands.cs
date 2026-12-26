using System.Numerics;
using System.Text.Json;
using Maxy.Runtime;

namespace Maxy.Automation;

/// <summary>A proposed edit never persists itself. Studio owns undo and the CLI owns file writes.</summary>
public sealed record CommandResult(object Data, Document? Updated = null);

public static class SceneCommands
{
    public static int Find(Document scene, string id)
    {
        if (Guid.TryParse(id, out var guid))
        {
            int byGuid = Array.FindIndex(scene.Items, n => n.Id == guid);
            if (byGuid >= 0) return byGuid;
        }
        int index = Array.FindIndex(scene.Items, n => n.Name == id);
        if (index < 0) throw new ArgumentException($"找不到对象 {id}");
        if (Array.FindIndex(scene.Items, index + 1, n => n.Name == id) >= 0)
            throw new ArgumentException($"存在多个同名对象 {id}，请使用 GUID");
        return index;
    }

    public static CommandResult Execute(GameProject project, Document scene, string command, JsonElement args)
    {
        var module = project.Module;
        switch (command)
        {
            case "project":
                return new(new
                {
                    name = project.Name, manifest = project.Manifest, module = project.ModuleName,
                    scene = project.ScenePath, count = scene.Items.Length,
                    prefabs = module.Prefabs.Select(p => new { kind = p.Kind, title = p.Title, unique = p.Unique, scriptable = p.Scriptable }).ToArray(),
                    components = Playback.Catalog(module),
                    typedFields = Playback.Catalog(module).Keys.ToDictionary(key => key, key =>
                        Playback.TypedFields(module, key).Values.Select(field => new
                        {
                            field.Name, field.Title, kind = field.Kind.ToString(), field.Unit, field.Default, field.Choices
                        }).ToArray())
                });
            case "tree":
                return new(new { items = scene.Items.Select(n => new
                {
                    id = n.Id, name = n.Name, kind = n.Kind, parent = n.Parent, components = n.Components.Keys.ToArray()
                }).ToArray() });
            case "validate":
                Validate(module, scene);
                return new(new { valid = true, count = scene.Items.Length });
            case "step":
                return new(Step(module, scene, args));
            case "create-object":
            {
                string kind = Required(args, "kind");
                var prefab = module.Prefabs.SingleOrDefault(p => p.Kind == kind)
                    ?? throw new ArgumentException($"未知预制体 {kind}");
                int count = scene.Items.Count(n => n.Kind == kind);
                if (prefab.Unique && count > 0) throw new ArgumentException($"{kind} 只能有一个实例");
                if (prefab.RootOnly && args.TryGetProperty("parent", out _))
                    throw new ArgumentException("此预制体必须位于场景根层级");
                var child = new Node(Optional(args, "name") ?? $"{prefab.Title} {count + 1}", kind)
                {
                    Parent = Optional(args, "parent") is { } parent ? scene.Items[Find(scene, parent)].Id : null
                };
                return Edited(module, scene with { Items = [.. scene.Items, child] }, child);
            }
            case "get":
            case "set":
            case "add-component":
            case "remove-component":
                break;
            default: throw new ArgumentException($"未知场景命令 {command}");
        }

        int index = Find(scene, Required(args, "id"));
        var node = scene.Items[index];
        if (command == "get") return new(Describe(module, scene, node));
        var updated = command == "set"
            ? Set(module, scene, node, args)
            : ChangeComponent(module, node, Required(args, "component"), command == "add-component");
        var copy = scene.Items.ToArray();
        copy[index] = updated;
        return Edited(module, scene with { Items = copy }, updated);
    }

    static CommandResult Edited(IGameModule module, Document scene, Node node)
    {
        Validate(module, scene);
        return new(Describe(module, scene, node), scene);
    }

    static void Validate(IGameModule module, Document scene)
    {
        scene.Validate();
        module.Validate(scene);
        Playback.ValidateComponents(module, scene);
        foreach (var node in scene.Items)
            foreach (var field in module.Fields(scene, node)) _ = field.Read(node);
    }

    static object Describe(IGameModule module, Document scene, Node n)
    {
        var catalog = Playback.Catalog(module);
        var components = n.Components.ToDictionary(pair => pair.Key, pair =>
        {
            var fields = catalog.GetValueOrDefault(pair.Key) ?? new();
            foreach (var entry in pair.Value) fields[entry.Key] = entry.Value;
            var typedFields = Playback.TypedFields(module, pair.Key).Values.ToDictionary(f => f.Name, f => n.TypedValue(pair.Key, f));
            return new { enabled = !n.DisabledComponents.Contains(pair.Key), fields, typedFields };
        });
        return new
        {
            id = n.Id, name = n.Name, kind = n.Kind, parent = n.Parent, script = n.Script,
            transform = new { x = n.X, y = n.Y, z = n.Z, pitch = n.Pitch, yaw = n.Yaw, roll = n.Roll,
                scale = n.Scale, scaleX = n.Scaling.X, scaleY = n.Scaling.Y, scaleZ = n.Scaling.Z },
            parameters = module.Fields(scene, n).ToDictionary(f => f.Key, f => f.Read(n)),
            components
        };
    }

    static Node ChangeComponent(IGameModule module, Node node, string key, bool add)
    {
        var fields = new Dictionary<string, Dictionary<string, float>>(node.Components);
        var disabled = new HashSet<string>(node.DisabledComponents);
        if (add)
        {
            if (!Playback.Catalog(module).ContainsKey(key)) throw new ArgumentException($"未知组件 {key}");
            if (!fields.TryAdd(key, new())) throw new ArgumentException($"对象上已有组件 {key}");
        }
        else
        {
            if (!fields.Remove(key)) throw new ArgumentException($"对象上没有组件 {key}");
            disabled.Remove(key);
        }
        var typed = new Dictionary<string, Dictionary<string, string>>(node.TypedComponents);
        if (!add) typed.Remove(key);
        return node with { Components = fields, DisabledComponents = disabled, TypedComponents = typed };
    }

    static Node Set(IGameModule module, Document scene, Node node, JsonElement args)
    {
        string field = Required(args, "field");
        if (!args.TryGetProperty("value", out var value)) throw new ArgumentException("缺少参数 value");
        if (Optional(args, "component") is { } key)
        {
            if (!node.Components.TryGetValue(key, out var properties)) throw new ArgumentException($"对象上没有组件 {key}");
            if (field == "enabled")
            {
                if (value.ValueKind is not (JsonValueKind.False or JsonValueKind.True))
                    throw new ArgumentException("enabled 需要 true 或 false");
                var disabled = new HashSet<string>(node.DisabledComponents);
                if (value.GetBoolean()) disabled.Remove(key); else disabled.Add(key);
                return node with { DisabledComponents = disabled };
            }
            if (Playback.TypedFields(module, key).TryGetValue(field, out var info))
            {
                var text = value.ValueKind switch
                {
                    JsonValueKind.String => value.GetString()!,
                    JsonValueKind.Number when info.Kind == FieldKind.Int => value.GetRawText(),
                    JsonValueKind.True or JsonValueKind.False when info.Kind == FieldKind.Bool => value.GetRawText(),
                    _ => throw new ArgumentException($"{key}.{field} 需要 {info.Kind}")
                };
                if (!info.IsValid(text)) throw new ArgumentException($"无效参数 {key}.{field} 需要 {info.Kind}");
                return node.WithTypedValue(key, field, text);
            }
            if (Playback.Catalog(module).GetValueOrDefault(key)?.ContainsKey(field) != true)
                throw new ArgumentException($"未知组件字段 {key}.{field}");
            return node with { Components = new(node.Components) { [key] = new(properties) { [field] = Number(value, field) } } };
        }
        if (field.Equals("Name", StringComparison.OrdinalIgnoreCase)) return node with { Name = Required(args, "value") };
        float v = Number(value, field);
        string keyName = field.ToLowerInvariant();
        var prefab = module.Prefabs.SingleOrDefault(p => p.Kind == node.Kind);
        if (keyName is "scale" or "scalex" or "scaley" or "scalez")
        {
            if (prefab?.FixedSize == true) throw new ArgumentException("对象尺寸固定，不能设置缩放");
            var axes = node.Scaling;
            if (keyName == "scale") axes *= v / node.Scale;
            else axes["xyz".IndexOf(keyName[^1])] = v;
            for (int i = 0; i < 3; i++)
                if (!float.IsFinite(axes[i]) || axes[i] <= 0 ||
                    prefab != null && (axes[i] < prefab.MinScale || axes[i] > prefab.MaxScale))
                    throw new ArgumentException("缩放超出预制体允许的范围");
            return node with { Scale = axes.X, ScaleY = axes.Y / axes.X, ScaleZ = axes.Z / axes.X };
        }
        if (prefab?.Grounded == true && keyName is "y" or "pitch" or "roll")
            throw new ArgumentException("该玩法对象固定高度与倾斜角。");
        return keyName switch
        {
            "x" => node with { X = v }, "y" => node with { Y = v }, "z" => node with { Z = v },
            "pitch" => node with { Pitch = v }, "yaw" => node with { Yaw = v }, "roll" => node with { Roll = v },
            _ => module.Fields(scene, node).SingleOrDefault(f => f.Key == field)?.Write(node, v)
                ?? throw new ArgumentException($"未知对象字段 {field}")
        };
    }

    static object Step(IGameModule module, Document scene, JsonElement args)
    {
        int requested = 60;
        if (args.TryGetProperty("frames", out var frames) &&
            (frames.ValueKind != JsonValueKind.Number || !frames.TryGetInt32(out requested) || requested is < 1 or > 36000))
            throw new ArgumentException("frames 必须为 1 至 36000 的整数");
        float Axis(string key)
        {
            float x = args.TryGetProperty(key, out var value) ? Number(value, key) : 0;
            return Math.Abs(x) <= 1 ? x : throw new ArgumentException($"{key} 取值范围为 -1 至 1");
        }
        var input = new Vector2(Axis("x"), Axis("y"));
        if (input.LengthSquared() > 1) input = Vector2.Normalize(input);
        Validate(module, scene);
        using var session = Playback.Start(module, scene);
        int completed = 0;
        while (completed < requested && session.Result == null) { session.Step(input); completed++; }
        return new { requested, frames = completed, hud = session.Hud, hint = session.Hint, result = session.Result };
    }

    static float Number(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Number && value.TryGetSingle(out var number) && float.IsFinite(number)
            ? number : throw new ArgumentException($"{name} 需要有限数值");

    static string? Optional(JsonElement args, string name) =>
        args.TryGetProperty(name, out _) ? Required(args, name) : null;

    static string Required(JsonElement args, string name) =>
        args.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String &&
        value.GetString() is string text && !string.IsNullOrWhiteSpace(text)
            ? text : throw new ArgumentException($"需要非空字符串参数 {name}");
}
