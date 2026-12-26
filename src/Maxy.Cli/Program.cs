using System.Globalization;
using System.Text;
using System.Text.Json;
using Maxy.Automation;
using Maxy.Debugging;
using Maxy.Runtime;

Console.OutputEncoding = new UTF8Encoding(false);
var output = Console.Out;
Console.SetOut(Console.Error); // Project constructors, scripts and Dispose may write to Console.
return Maxy.Cli.CommandLine.Run(args, output);

namespace Maxy.Cli
{
    public static class CommandLine
    {
        static readonly JsonSerializerOptions Json = new()
        {
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        // Argument names ending in ? are optional. --project is mandatory for project operations.
        static readonly Dictionary<string, string[]> Commands = new()
        {
            ["debug-status"] = ["endpoint?"], ["debug-tree"] = ["endpoint?"],
            ["debug-logs"] = ["endpoint?"], ["debug-scripts"] = ["endpoint?"],
            ["debug-get"] = ["id", "endpoint?"], ["debug-set"] = ["id", "field", "value", "endpoint?"],
            ["debug-pause"] = ["endpoint?"], ["debug-resume"] = ["endpoint?"],
            ["templates"] = [], ["new"] = ["editor-root?", "template?"],
            ["packages"] = ["network?", "web?", "api-only?", "maps?", "prefabs?", "gi?", "screen?", "reflection?", "ray?", "geometry?", "save?"],
            ["export"] = ["editor-root?"],
            ["project"] = [], ["tree"] = [], ["get"] = ["id"], ["validate"] = [],
            ["step"] = ["frames?", "x?", "y?"],
            ["create-object"] = ["kind", "name?", "parent?", "save?"],
            ["set"] = ["id", "field", "value", "component?", "save?"],
            ["add-component"] = ["id", "component", "save?"],
            ["remove-component"] = ["id", "component", "save?"]
        };

        public static int Run(string[] args, TextWriter output)
        {
            try
            {
                object result = Execute(args);
                output.WriteLine(JsonSerializer.Serialize(result, Json));
                return 0;
            }
            catch (Exception e)
            {
                output.WriteLine(JsonSerializer.Serialize(new { ok = false, error = e.GetBaseException().Message }, Json));
                return 1;
            }
        }

        static object Execute(string[] args)
        {
            if (args.Length == 0 || args is ["help" or "--help" or "-h"])
                return new
                {
                    ok = true,
                    usage = "Maxy.Cli <command> --project <directory|Game.maxy> [--key value ...] [--save]",
                    player = "Maxy.Cli debug-status [--endpoint http://127.0.0.1:8731]   (MAXY_DEBUG_TOKEN)",
                    commands = Commands,
                    notes = new[]
                    {
                        "? 表示可选参数。打开项目会执行本地 C#，只使用可信项目。",
                        "new 直接创建项目。场景修改默认仅预览，指定 --save 才会写入磁盘。不要和编辑器同时保存。",
                        "id 支持 GUID 或唯一对象名。set 的 field 支持 Name、X/Y/Z、Pitch/Yaw/Roll、Scale（同比例）或 ScaleX/ScaleY/ScaleZ 或项目字段。",
                        "指定 --component 时使用脚本属性名或 enabled。step 默认 60 帧，允许 1 至 36000 帧，x 和 y 各为 -1 至 1。"
                    }
                };
            string command = args[0];
            if (!Commands.TryGetValue(command, out var fields)) throw new ArgumentException($"未知命令 {command}，请运行 --help");
            if (command == "templates" && args.Length == 1)
                return new { ok = true, command, saved = false, data = ProjectTemplate.All.Select(t => new { t.Id, t.Name, t.Dimension, t.Category, t.Description, t.SceneContent, t.Preview }) };
            bool debug = command.StartsWith("debug-", StringComparison.Ordinal);
            var options = new Dictionary<string, string>();
            for (int i = 1; i < args.Length; i++)
            {
                var token = args[i];
                if (!token.StartsWith("--", StringComparison.Ordinal)) throw new ArgumentException($"无效参数 {token}");
                var key = token[2..];
                if (key.EndsWith('?') || (debug || key != "project") && !fields.Contains(key) && !fields.Contains(key + "?"))
                    throw new ArgumentException($"命令 {command} 不支持 {token}");
                string value = "true";
                if (key != "save")
                {
                    if (++i == args.Length || args[i].StartsWith("--", StringComparison.Ordinal) || (key != "value" && string.IsNullOrWhiteSpace(args[i])))
                        throw new ArgumentException($"缺少 {token} 的值");
                    value = args[i];
                }
                if (!options.TryAdd(key, value)) throw new ArgumentException($"重复参数 {token}");
            }
            foreach (var key in debug ? fields : fields.Prepend("project"))
                if (!key.EndsWith('?') && !options.ContainsKey(key)) throw new ArgumentException($"缺少 --{key}");

            if (debug)
            {
                using var client = PlayerDebugClient.FromEnvironment(options.GetValueOrDefault("endpoint") ?? PlayerDebugClient.DefaultEndpoint);
                var data = DebugCommands.RunAsync(client, command, options.GetValueOrDefault("id"),
                    options.GetValueOrDefault("field"), options.GetValueOrDefault("value")).GetAwaiter().GetResult();
                return new { ok = true, command, saved = false, data = JsonSerializer.SerializeToElement(data, JsonSerializerOptions.Web) };
            }

            var path = Path.GetFullPath(options["project"]);
            if (command == "new")
            {
                string appRoot = Path.GetFullPath(options.GetValueOrDefault("editor-root") ?? Path.Combine(AppContext.BaseDirectory, "../.."));
                var manifest = ProjectFiles.Create(appRoot, path, options.GetValueOrDefault("template") ?? "empty");
                return new { ok = true, command, saved = true, data = new { manifest } };
            }

            using var project = GameProject.Open(path);
            if (command == "export")
            {
                string root = Path.GetFullPath(options.GetValueOrDefault("editor-root") ?? Path.Combine(AppContext.BaseDirectory, "../.."));
                var executable = ProjectFiles.Export(project, project.Scene, root);
                return new { ok = true, command, saved = true, data = new { executable } };
            }
            if (command == "packages")
            {
                bool write = options.ContainsKey("save");
                using var hold = write ? File.Open(project.Manifest, FileMode.Open, FileAccess.Read, FileShare.None) : null;
                var current = BuildSettings.Load(project.Root);
                var draft = current.Packages;
                if (options.TryGetValue("network", out var mode))
                    draft = draft with { Network = mode.ToLowerInvariant() switch
                    {
                        "auto" => PackageMode.Auto, "enabled" => PackageMode.Enabled, "disabled" => PackageMode.Disabled,
                        _ => throw new ArgumentException("--network 支持 auto、enabled 或 disabled。")
                    }};
                bool? Pick(string key, bool? currentValue) => options.TryGetValue(key, out var raw)
                    ? raw.ToLowerInvariant() switch
                    {
                        "auto" => null, "enabled" => true, "disabled" => false,
                        _ => throw new ArgumentException($"--{key} 支持 auto、enabled 或 disabled。")
                    } : currentValue;
                if (options.TryGetValue("web", out var web))
                    draft = draft with { WebDebug = bool.Parse(web), ApiOnly = false };
                if (options.TryGetValue("api-only", out var api))
                {
                    if (options.ContainsKey("web")) throw new ArgumentException("--web 和 --api-only 请只选一项。");
                    draft = draft with { WebDebug = bool.Parse(api), ApiOnly = bool.Parse(api) };
                }
                draft = draft with
                {
                    Maps = Pick("maps", draft.Maps), Prefabs = Pick("prefabs", draft.Prefabs),
                    RealtimeGI = Pick("gi", draft.RealtimeGI), ScreenGI = Pick("screen", draft.ScreenGI),
                    SoftwareReflections = Pick("reflection", draft.SoftwareReflections),
                    HardwareReflections = Pick("ray", draft.HardwareReflections),
                    VirtualGeometry = Pick("geometry", draft.VirtualGeometry)
                };
                var plan = PackagePlan.Resolve(project, project.Scene, draft);
                if (write) (current with { Packages = draft }).Save(project.Root);
                return new { ok = true, command, saved = write, data = new { mode = draft.Network.ToString(), plan } };
            }
            var input = new Dictionary<string, object>();
            foreach (var (key, value) in options)
            {
                if (key is "project" or "save") continue;
                input[key] = key switch
                {
                    "frames" => int.Parse(value, NumberStyles.Integer, CultureInfo.InvariantCulture),
                    "x" or "y" => Number(value),
                    "value" when !options.ContainsKey("component") && options["field"].Equals("Name", StringComparison.OrdinalIgnoreCase) => value,
                    "value" when options["field"] == "enabled" => bool.Parse(value),
                    "value" when options.TryGetValue("component", out var component) &&
                        Playback.TypedFields(project.Module, component).ContainsKey(options["field"]) => value,
                    "value" => Number(value),
                    _ => value
                };
            }

            bool save = options.ContainsKey("save");
            // The editor holds a shared read handle for the duration of a project session.
            using var lease = save ? File.Open(project.Manifest, FileMode.Open, FileAccess.Read, FileShare.None) : null;
            var scene = save ? Document.Load(project.ScenePath, project.Module) : project.Scene;
            var result = SceneCommands.Execute(project, scene, command, JsonSerializer.SerializeToElement(input));
            if (save)
            {
                if (result.Updated == null) throw new InvalidOperationException("没有可保存的修改");
                result.Updated.Save(project.ScenePath);
            }
            return new { ok = true, command, saved = save, data = result.Data };
        }

        static float Number(string text) => float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && float.IsFinite(value)
            ? value : throw new ArgumentException($"不是有效的有限数值 {text}");
    }
}
