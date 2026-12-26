using System.Globalization;
using System.Text.Json;

namespace Maxy.Debugging;

/// <summary>Shared CLI and MCP views over a Player session. No game assembly is loaded by these commands.</summary>
public static class DebugCommands
{
    public static async Task<object> RunAsync(PlayerDebugClient client, string command, string? id = null,
        string? field = null, object? value = null, CancellationToken token = default)
    {
        if (command is "debug-pause" or "debug-resume")
        {
            bool paused = command == "debug-pause";
            await client.PauseAsync(paused, token);
            return new { paused };
        }

        var state = await client.StateAsync(token);
        switch (command)
        {
            case "debug-status":
                return new { state.Project, state.Scene, state.Frame, state.Fps, state.FrameMs,
                    state.Paused, state.CanPause, count = state.Objects.Length };
            case "debug-tree":
                return state.Objects.Select(o => new { o.Id, o.Name, o.Active, components = o.Components.Select(c => c.Name) });
            case "debug-logs":
                return state.Logs;
            case "debug-scripts":
                return state.Objects.SelectMany(o => o.Components.Where(c => c.Fields.Any(f =>
                        f.Key.StartsWith("enable/", StringComparison.Ordinal) || f.Key.StartsWith("component/", StringComparison.Ordinal)))
                    .Select(c => new { o.Id, o.Name, component = c }));
            case "debug-get":
                return Resolve(state, id!);
            case "debug-set":
                var target = Resolve(state, id!);
                var control = target.Components.SelectMany(c => c.Fields).SingleOrDefault(f => f.Key == field)
                    ?? throw new ArgumentException("找不到字段。先读取对象，使用 fields 中的 key。");
                if (control.ReadOnly) throw new InvalidOperationException("该运行时字段只读。");
                object input = value switch
                {
                    JsonElement e when e.ValueKind is JsonValueKind.True or JsonValueKind.False => e.GetBoolean(),
                    JsonElement e when e.ValueKind == JsonValueKind.Number => e.GetSingle(),
                    string s when bool.TryParse(s, out var b) => b,
                    string s when float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) => n,
                    _ => throw new ArgumentException("字段值必须是布尔值或有限数值。")
                };
                if ((control.Type == "bool") != (input is bool) ||
                    input is float x && (!float.IsFinite(x) || x < control.Min || x > control.Max))
                    throw new ArgumentException("字段类型不匹配或超出范围。");
                await client.EditAsync(target.Id, control.Key, input, token);
                return new { target.Id, field, value = input, temporary = true };
            default: throw new ArgumentException("未知 Player 调试命令。");
        }
    }

    static DebugObject Resolve(DebugState state, string name)
    {
        var candidates = (Guid.TryParse(name, out var id)
                ? state.Objects.Where(o => o.Id == id) : state.Objects.Where(o => o.Name == name))
            .Take(2).ToArray();
        return candidates.Length switch
        {
            1 => candidates[0],
            0 => throw new ArgumentException("找不到运行时对象。"),
            _ => throw new ArgumentException("对象名不唯一，请提供 GUID。")
        };
    }
}
