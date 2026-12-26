using Maxy.Runtime;
using System.Text.Json;

namespace Maxy.Player;

// Accessed only between simulation steps on the Avalonia thread.
sealed class DebugInspection(GameProject project, Func<IPlaySession> session,
    Func<bool> paused, Action<bool> pause, Action<Document> show)
{
    readonly Queue<object> logs = new();
    Document scene = project.Scene;
    long frame;
    double averageMs;
    bool CanPause => !ReadOnly && session().Result == null;
#if MAXY_NETWORK
    bool ReadOnly => session() is NetworkSession;
#else
    bool ReadOnly => false;
#endif

    public void Present(double seconds)
    {
        frame++;
        averageMs = frame == 1 ? seconds * 1000 : .9 * averageMs + .1 * seconds * 1000;
    }

    public void Reset()
    {
        scene = project.Scene;
        show(scene);
        Log("info", "已重置运行场景");
    }

    public void ScriptMessage(ScriptLog entry) =>
        Log(entry.Level.ToString().ToLowerInvariant(), $"{entry.EntityName} / {entry.Component}   {entry.Message}");

    public void Log(string level, string text)
    {
        if (logs.Count == 100) logs.Dequeue();
        logs.Enqueue(new { level, time = DateTime.Now.ToString("HH:mm:ss.fff"), message = text[..Math.Min(text.Length, 512)] });
    }

    // The same definitions are used to produce fields and to validate incoming writes.
    sealed record Control(string Group, string Key, string Label, object Value, float Min, float Max, Func<Node, float, Node>? Write)
    {
        public object Field => new
        {
            key = Key, label = Label, value = Value, type = Value is bool ? "bool" : "number",
            min = Min, max = Max, step = .01, readOnly = Write == null
        };
    }

    IEnumerable<Control> Controls(Document view, Node n)
    {
        var module = project.Module;
        var prefab = module.Prefabs.FirstOrDefault(p => p.Kind == n.Kind);
        if (module.SupportsActivation)
            yield return new("对象", "active", "启用", !n.Inactive, 0, 1, (a,v) => a with { Inactive = v == 0 });
        yield return new("变换", "x", "位置 X", n.X, -10000, 10000, (a,v) => a with { X = v });
        if (prefab?.Grounded != true)
            yield return new("变换", "y", "位置 Y", n.Y, -10000, 10000, (a,v) => a with { Y = v });
        yield return new("变换", "z", "位置 Z", n.Z, -10000, 10000, (a,v) => a with { Z = v });
        yield return new("变换", "pitch", "旋转 X", n.Pitch, -3600, 3600, (a,v) => a with { Pitch = v });
        yield return new("变换", "yaw", "旋转 Y", n.Yaw, -3600, 3600, (a,v) => a with { Yaw = v });
        yield return new("变换", "roll", "旋转 Z", n.Roll, -3600, 3600, (a,v) => a with { Roll = v });
        if (prefab is { FixedSize: false } p)
        {
            yield return new("变换", "sx", "缩放 X", n.Scale, p.MinScale, p.MaxScale,
                (a,v) => a with { Scale = v, ScaleY = a.Scaling.Y / v, ScaleZ = a.Scaling.Z / v });
            yield return new("变换", "sy", "缩放 Y", n.Scaling.Y, p.MinScale, p.MaxScale, (a,v) => a with { ScaleY = v / a.Scale });
            yield return new("变换", "sz", "缩放 Z", n.Scaling.Z, p.MinScale, p.MaxScale, (a,v) => a with { ScaleZ = v / a.Scale });
        }
        foreach (var f in module.Fields(view, n))
            yield return new(f.Group, "parameter/" + f.Key, f.Label, f.Read(n), f.Min, f.Max,
                Playback.VisualState(view, session()).Game is ILiveEditSession ? f.Write : null);
        foreach (var name in n.Components.Keys)
        {
            string title = Playback.Title(module, name);
            yield return new(title, "enable/" + name, "启用组件", !n.DisabledComponents.Contains(name), 0, 1,
                (a,v) =>
                {
                    var disabled = new HashSet<string>(a.DisabledComponents);
                    if (v == 0) disabled.Add(name); else disabled.Remove(name);
                    return a with { DisabledComponents = disabled };
                });
            foreach (var (key, value) in n.Components[name])
            {
                yield return new(title, $"component/{name}/{key}", Playback.Title(module, name, key),
                    value, -10000, 10000, (a,v) => a with
                    {
                        Components = new(a.Components) { [name] = new(a.Components[name]) { [key] = v } }
                    });
            }
        }
    }

    public object State()
    {
        var play = session();
        var (view, inner) = Playback.VisualState(scene, play);
        var objects = new List<object>();
        var mapName = Path.GetFileName(project.ScenePath);
#if MAXY_NETWORK
        if (play is NetworkSession { DisplayScene: { } display }) view = display;
        if (play is NetworkSession net)
        {
            if (net.MapName != null) mapName = net.MapName + ".scene";
            foreach (var player in net.Players)
                objects.Add(new { id = player.Id, name = $"P{player.Number}", active = true, components = new[]
                {
                    new { name = "联机角色", fields = new[]
                    {
                        new Control("", "x", "位置 X", player.Position.X, 0, 0, null).Field,
                        new Control("", "z", "位置 Z", player.Position.Y, 0, 0, null).Field,
                        new Control("", "score", "分数", player.Score, 0, 0, null).Field
                    }}
                }});
        }
#endif
        var inactive = view.InactiveIds();
        foreach (var node in view.Items)
        {
            var controls = Controls(view, node);
            if (ReadOnly) controls = controls.Select(c => c with { Write = null });
            else if (project.Module is IGizmoPose pose)
            {
                var world = pose.GizmoMatrix(view, inner, node).Translation;
                controls = controls.Concat([
                    new Control("世界坐标", "worldX", "位置 X", world.X, 0, 0, null),
                    new Control("世界坐标", "worldY", "位置 Y", world.Y, 0, 0, null),
                    new Control("世界坐标", "worldZ", "位置 Z", world.Z, 0, 0, null)
                ]);
            }
            var components = controls.GroupBy(c => c.Group)
                .Select(group => new { name = group.Key, fields = group.Select(c => c.Field).ToArray() }).ToArray();
            objects.Add(new { id = node.Id, name = node.Name, active = !inactive.Contains(node.Id), components });
        }
        bool stopped = paused() || play.Result != null;
        return new
        {
            project = project.Name,
            scene = mapName, frame,
            fps = stopped || averageMs <= 0 ? 0 : Math.Round(1000 / averageMs, 1),
            frameMs = stopped ? 0 : Math.Round(averageMs, 2),
            paused = paused(), canPause = CanPause, objects, logs = logs.ToArray()
        };
    }

    public void Apply(string route, JsonElement body)
    {
        if (ReadOnly) throw new InvalidOperationException();
        if (route == "/api/pause")
        {
            if (!CanPause) throw new InvalidOperationException();
            pause(body.GetProperty("paused").GetBoolean());
            return;
        }

        var id = body.GetProperty("id").GetGuid();
        var key = body.GetProperty("key").GetString();
        var index = Array.FindIndex(scene.Items, n => n.Id == id);
        if (index < 0) throw new InvalidOperationException();
        var node = scene.Items[index];
        var control = Controls(scene, node).Single(c => c.Key == key);
        var value = body.GetProperty("value");
        float number = control.Value is bool ? value.GetBoolean() ? 1 : 0 : value.GetSingle();
        if (!float.IsFinite(number) || number < control.Min || number > control.Max || control.Write == null)
            throw new InvalidOperationException();

        var next = new Document([.. scene.Items]);
        next.Items[index] = control.Write(node, number);
        Playback.ApplyEdit(project.Module, session(), scene, next);
        scene = next;
        show(scene);
        Log("info", $"{node.Name} / {control.Label} 已更新");
    }
}
