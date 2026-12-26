using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Avalonia.Threading;
using Maxy.Automation;

namespace Maxy.Studio;

sealed partial class Studio
{
    static string PipeName => $"maxy-studio-{Environment.ProcessId}";
    CancellationTokenSource? bridge;
    int requests;
    string McpStatus => bridge == null ? "未启用连接" :
        $"本机 PID {Environment.ProcessId}   ·   {(preferences.McpAllowEdits ? "允许编辑" : "只读")}   ·   已处理 {requests} 次请求";

    void ConfigureMcp()
    {
        StopMcp();
        if (!preferences.McpEnabled || Program.Args.Any(a => a.StartsWith("--verify", StringComparison.Ordinal))) return;
        bridge = new();
        var owner = bridge;
        _ = Task.Run(() => ServeEditor(owner));
    }

    void StopMcp()
    {
        bridge?.Cancel();
        bridge = null;
    }

    async Task ServeEditor(CancellationTokenSource owner)
    {
        var token = owner.Token;
        try
        {
            while (!token.IsCancellationRequested)
            {
                await using var pipe = new NamedPipeServerStream(PipeName, PipeDirection.InOut, 2,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(token);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(12));
                var ct = timeout.Token;
                try
                {
                    string response;
                    try
                    {
                        using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
                        var buffer = new char[32768];
                        int n = 0;
                        while (true)
                        {
                            if (n == buffer.Length) throw new InvalidDataException("MCP request exceeds 32 KiB of text");
                            var read = await reader.ReadAsync(buffer.AsMemory(n), ct);
                            if (read == 0) throw new EndOfStreamException();
                            var end = Array.IndexOf(buffer, '\n', n, read);
                            if (end >= 0) { n = end; break; }
                            n += read;
                        }
                        using var doc = JsonDocument.Parse(buffer.AsMemory(0, n));
                        var command = doc.RootElement.GetProperty("command").GetString() ?? "";
                        var args = doc.RootElement.GetProperty("arguments").Clone();
                        response = await Dispatcher.UIThread.InvokeAsync(() =>
                        {
                            ct.ThrowIfCancellationRequested();
                            if (bridge != owner) throw new InvalidOperationException("Studio session closed");
                            requests++;
                            return JsonSerializer.Serialize(new { ok = true, result = EditorCommand(command, args) });
                        });
                    }
                    catch (Exception ex) { response = JsonSerializer.Serialize(new { ok = false, error = ex.GetBaseException().Message }); }
                    await pipe.WriteAsync(Encoding.UTF8.GetBytes(response + "\n"), ct);
                }
                catch (Exception ex) when (ex is IOException or OperationCanceledException) { }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (bridge != owner) return;
                bridge = null;
                Log("MCP 连接失败  " + ex.Message, LogLevel.Error, ex.ToString());
            });
        }
        finally { owner.Dispose(); }
    }

    object EditorCommand(string command, JsonElement args)
    {
        object Status() => new
        {
            pid = Environment.ProcessId, project = project.Name, playing = view.Game != null,
            paused, compiling, queued = playRequested, failed, dirty = saved != EditableScene,
            canEdit = preferences.McpAllowEdits, selected = view.Selection.Select(i => view.Scene.Items[i].Id).ToArray(),
            time = view.Time, message = status.Text
        };
        bool read = command is "studio.status" or "project" or "get" or "tree" or "validate";
        if (!read)
        {
            if (!preferences.McpAllowEdits) throw new InvalidOperationException("MCP 为只读，请在偏好设置中允许编辑。");
            if (closing || !IsEnabled || drag != null || numericStart != null || activeInspectorField != null || OwnedWindows.Any(w => w.IsVisible && !w.ShowInTaskbar && w.IsActive))
                throw new InvalidOperationException("请先完成编辑器中的当前操作。");
        }
        switch (command)
        {
            case "studio.status": return Status();
            case "studio.select":
                Select([SceneCommands.Find(view.Scene, args.GetProperty("id").GetString()!)], false);
                break;
            case "studio.play":
                if (paused) Pause();
                else if (view.Game == null) Toggle();
                if (view.Game == null && !playRequested) throw new InvalidOperationException(status.Text);
                break;
            case "studio.pause":
                if (view.Game == null) throw new InvalidOperationException("请先开始试玩");
                if (!paused) Pause();
                break;
            case "studio.step":
                if (!paused) throw new InvalidOperationException("请先暂停试玩");
                OneStep();
                break;
            case "studio.stop":
                playRequested = stepRequested = false;
                if (view.Game != null) Toggle();
                break;
            case "studio.save":
                if (!Save()) throw new InvalidOperationException(status.Text);
                break;
            case "studio.undo":
            case "studio.redo":
                bool back = command == "studio.undo";
                var from = back ? undo : redo;
                int count = from.Count;
                if (count == 0) throw new InvalidOperationException("没有可恢复的编辑");
                Restore(from, back ? redo : undo);
                if (count == from.Count) throw new InvalidOperationException(status.Text);
                break;
            case "project": case "tree": case "get": case "validate":
            case "set": case "create-object": case "add-component": case "remove-component":
                var result = SceneCommands.Execute(project, view.Scene, command, args);
                if (result.Updated is { } next && !next.Items.SequenceEqual(view.Scene.Items))
                {
                    Edit(next);
                    if (view.Scene != next) throw new InvalidOperationException(status.Text);
                }
                return result.Data;
            default: throw new InvalidOperationException("Unknown Studio command");
        }
        return Status();
    }
}
