using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;

var path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../src/Maxy.Mcp/bin",
    new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name, "net10.0", "Maxy.Mcp.exe"));
var temp = Directory.CreateTempSubdirectory("MaxySkill-");
var skill = temp.CreateSubdirectory("check-object");
var prompt = Path.Combine(skill.FullName, "SKILL.md");
var exercise = args is ["--live-test", _];
var live = exercise || args is ["--live", _];
var pid = live ? int.Parse(args[1]) : Environment.ProcessId;
using var timer = new CancellationTokenSource(TimeSpan.FromSeconds(60));
var token = timer.Token;
try
{
    File.WriteAllText(prompt, "---\ndescription: Check object\n---\n检查 {{input}}");
    await Run(false);
    await Run(true);
    Console.WriteLine("PASS MCP handshake, prompt rendering, tool discovery, named pipe routing, read-only restrictions");
}
finally
{
    File.Delete(prompt);
    skill.Delete();
    temp.Delete();
}

async Task Run(bool readOnly)
{
    var start = new ProcessStartInfo(path)
    {
        RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true,
        StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
        ArgumentList = { "--skills", temp.FullName }
    };
    if (readOnly) start.ArgumentList.Add("--read-only");
    // Run without --pid only in the isolated auto-discovery check.
    if (!args.Contains("--auto") || readOnly)
    {
        start.ArgumentList.Add("--pid");
        start.ArgumentList.Add(pid.ToString());
    }
    using var process = Process.Start(start)!;
    try
    {
        var count = 0;
        async Task<JsonElement> Send(string method, object parameters, bool error = false)
        {
            int id = ++count;
            await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id, method, @params = parameters }));
            while (true)
            {
                var json = await process.StandardOutput.ReadLineAsync(token) ?? throw new Exception("MCP exited");
                var reply = JsonSerializer.Deserialize<JsonElement>(json);
                if (!reply.TryGetProperty("id", out var msgId) || msgId.GetInt32() != id) continue;
                if (!reply.TryGetProperty(error ? "error" : "result", out var result)) throw new Exception(json);
                return result;
            }
        }
        var handshake = await Send("initialize", new { protocolVersion = "2025-11-25", capabilities = new { }, clientInfo = new { name = "Maxy Test", version = "1" } });
        if (handshake.GetProperty("protocolVersion").GetString() != "2025-11-25") throw new Exception(handshake.ToString());
        await process.StandardInput.WriteLineAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
        var tools = (await Send("tools/list", new { })).GetProperty("tools");
        if (tools.GetArrayLength() != (readOnly ? 5 : 17)) throw new Exception(tools.ToString());
        var skills = (await Send("prompts/list", new { })).GetProperty("prompts");
        if (skills.GetArrayLength() != 1 || skills[0].GetProperty("name").GetString() != "check-object") throw new Exception(skills.ToString());
        var output = await Send("prompts/get", new { name = "check-object", arguments = new { input = "方块" } });
        if (output.GetProperty("messages")[0].GetProperty("content").GetProperty("text").GetString() != "检查 方块") throw new Exception(output.ToString());
        await Send("prompts/get", new { name = "../check-object" }, true);
        if (readOnly) await Send("tools/call", new { name = "maxy_save" }, true);
        else await Send("tools/call", new { name = "maxy_set", arguments = new { id = "cube" } }, true);

        Task mock = live ? Task.CompletedTask : Respond();
        var status = await Send("tools/call", new { name = "maxy_status", arguments = new { } });
        if (status.TryGetProperty("isError", out var flag) && flag.GetBoolean()) throw new Exception(status.ToString());
        await mock;
        var text = status.GetProperty("content")[0].GetProperty("text").GetString();
        if (!live && text != """{"scene":1}""") throw new Exception(text);
        if (live) Console.WriteLine(text);
        if (exercise && !readOnly)
        {
            async Task<JsonElement> Call(string tool, object? arguments = null)
            {
                var result = await Send("tools/call", new { name = "maxy_" + tool, arguments = arguments ?? new { } });
                if (result.TryGetProperty("isError", out var error) && error.GetBoolean())
                    throw new Exception(tool + " failed: " + result.ToString());
                return JsonSerializer.Deserialize<JsonElement>(result.GetProperty("content")[0].GetProperty("text").GetString()!);
            }
            async Task Wait(bool playing, bool paused)
            {
                for (int i = 0; i < 80; i++)
                {
                    var state = await Call("status");
                    if (state.GetProperty("playing").GetBoolean() == playing &&
                        state.GetProperty("paused").GetBoolean() == paused) return;
                    await Task.Delay(100, token);
                }
                throw new Exception("Timed out waiting for Studio");
            }
            await Wait(false, false);
            var before = (await Call("tree")).GetProperty("items").GetRawText();
            var cube = await Call("create_object", new { kind = "Cube", name = "McpCheck-" + Guid.NewGuid().ToString("N") });
            var id = cube.GetProperty("id").GetGuid();
            await Call("set", new { id, field = "X", value = 2.25 });
            async Task<double> X() => (await Call("get", new { id })).GetProperty("transform").GetProperty("x").GetDouble();
            if (await X() != 2.25) throw new Exception("Set did not update live position");
            await Call("undo");
            if (await X() != 0) throw new Exception("Undo failed");
            await Call("play");
            await Wait(true, false);
            await Call("pause");
            await Wait(true, true);
            await Call("step");
            await Wait(true, true);
            await Call("stop");
            await Wait(false, false);
            await Call("undo");
            if ((await Call("tree")).GetProperty("items").GetRawText() != before) throw new Exception("Tree not restored");
            Console.WriteLine("PASS live create/set/get/undo/play/pause/step/stop/undo, tree restored");
        }
        process.StandardInput.Close();
        await process.WaitForExitAsync(token);
        if (process.ExitCode != 0) throw new Exception("MCP failed at shutdown");
    }
    finally
    {
        if (!process.HasExited) process.Kill();
    }
}

async Task Respond()
{
    using var pipe = new NamedPipeServerStream($"maxy-studio-{pid}", PipeDirection.InOut, 1,
        PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
    await pipe.WaitForConnectionAsync(token);
    using var reader = new StreamReader(pipe, leaveOpen: true);
    var payload = JsonSerializer.Deserialize<JsonElement>((await reader.ReadLineAsync(token))!);
    if (payload.GetProperty("command").GetString() != "studio.status" ||
        payload.GetProperty("arguments").GetRawText() != "{}") throw new Exception(payload.ToString());
    await pipe.WriteAsync(Encoding.UTF8.GetBytes("{\"ok\":true,\"result\":{\"scene\":1}}\n"), token);
}
