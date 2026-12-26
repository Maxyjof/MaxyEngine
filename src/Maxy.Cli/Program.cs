using System.Globalization;
using System.Text;
using System.Text.Json;
using Maxy.Automation;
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

        // Argument names ending in ? are optional. --project is mandatory except for help.
        static readonly Dictionary<string, string[]> Commands = new()
        {
            ["new"] = ["editor-root?"],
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
            var options = new Dictionary<string, string>();
            for (int i = 1; i < args.Length; i++)
            {
                var token = args[i];
                if (!token.StartsWith("--", StringComparison.Ordinal)) throw new ArgumentException($"无效参数 {token}");
                var key = token[2..];
                if (key.EndsWith('?') || key != "project" && !fields.Contains(key) && !fields.Contains(key + "?"))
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
            foreach (var key in fields.Prepend("project"))
                if (!key.EndsWith('?') && !options.ContainsKey(key)) throw new ArgumentException($"缺少 --{key}");

            var path = Path.GetFullPath(options["project"]);
            if (command == "new")
            {
                string appRoot = Path.GetFullPath(options.GetValueOrDefault("editor-root") ?? Path.Combine(AppContext.BaseDirectory, "../.."));
                var manifest = ProjectFiles.Create(appRoot, path);
                return new { ok = true, command, saved = true, data = new { manifest } };
            }

            using var project = GameProject.Open(path);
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
