using System.Text.Json;
using Maxy.Automation;
using Maxy.Cli;
using Maxy.Runtime;

var root = Directory.CreateTempSubdirectory("MaxyAutomation-");
try
{
    var template = root.CreateSubdirectory("Templates/Sandbox");
    var bin = template.CreateSubdirectory("Bin");
    File.Copy(typeof(Sandbox.GameModule).Assembly.Location, Path.Combine(bin.FullName, "Sandbox.dll"));
    File.Copy(Path.Combine(AppContext.BaseDirectory, "Game.maxy"), Path.Combine(template.FullName, "Game.maxy"));
    new Document([]).Save(Path.Combine(template.FullName, "Main.scene"));
    string project = Path.Combine(root.FullName, "带空格 Game");
    var scene = Path.Combine(project, "Main.scene");
    static JsonElement Run(bool success, params string[] argv)
    {
        using var output = new StringWriter();
        int exitCode = CommandLine.Run(argv, output);
        var json = JsonSerializer.Deserialize<JsonElement>(output.ToString());
        if (json.GetProperty("ok").GetBoolean() != success || exitCode != (success ? 0 : 1))
            throw new Exception($"Unexpected CLI result {string.Join(' ', argv)} => {output}");
        return json;
    }
    JsonElement Ok(string command, params string[] args) => Run(true, [command, "--project", project, .. args]);
    void Fail(string command, params string[] args) => Run(false, [command, "--project", project, .. args]);
    static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    Run(true, "--help");
    Run(false, "tree");
    Run(false, "bad");
    Ok("new", "--editor-root", root.FullName);
    Fail("new", "--editor-root", root.FullName);
    Ok("project");
    var created = Ok("create-object", "--kind", "Visitor", "--name", "玩家", "--save").GetProperty("data");
    var guid = created.GetProperty("id").GetString()!;
    Ok("create-object", "--kind", "Torus", "--name", "圆环", "--parent", guid, "--save");
    var entries = Ok("tree").GetProperty("data").GetProperty("items");
    Check(entries.GetArrayLength() == 2 && entries[1].GetProperty("parent").GetString() == guid, "Bad tree");
    var axes = Ok("set", "--id", guid, "--field", "ScaleX", "--value", "2")
        .GetProperty("data").GetProperty("transform");
    Check(axes.GetProperty("scaleX").GetSingle() == 2 && axes.GetProperty("scaleY").GetSingle() == 1
        && axes.GetProperty("scaleZ").GetSingle() == 1, "X axis changed other axes");
    var original = File.ReadAllText(scene);
    var preview = Ok("set", "--id", guid, "--field", "MoveSpeed", "--value", "6.25");
    Check(!preview.GetProperty("saved").GetBoolean() &&
        preview.GetProperty("data").GetProperty("parameters").GetProperty("MoveSpeed").GetSingle() == 6.25f, "Bad preview");
    Fail("set", "--id", guid, "--field", "MoveSpeed", "--value", "120", "--save");
    Fail("set", "--id", "圆环", "--field", "Metallic", "--value", "1.01", "--save");
    Fail("set", "--id", "圆环", "--field", "Roughness", "--value", "-0.01", "--save");
    Fail("set", "--id", guid, "--field", "Scale", "--value", "-1", "--save");
    Fail("set", "--id", guid, "--field", "X", "--value", "NaN", "--save");
    Fail("set", "--id", guid, "--field", "X", "--value", "3", "--save", "--save");
    Fail("add-component", "--id", guid, "--component", "Unknown", "--save");
    Check(File.ReadAllText(scene) == original, "Preview or error persisted");
    Ok("set", "--id", guid, "--field", "X", "--value", "-1.7", "--save");
    Ok("set", "--id", guid, "--field", "MoveSpeed", "--value", "6.25", "--save");
    Ok("set", "--id", "圆环", "--field", "Metallic", "--value", "1", "--save");
    Ok("set", "--id", "圆环", "--field", "Roughness", "--value", "0.25", "--save");
    Ok("add-component", "--id", "圆环", "--component", "Spin", "--save");
    Ok("set", "--id", "圆环", "--component", "Spin", "--field", "Speed", "--value", "90", "--save");
    Ok("set", "--id", "圆环", "--component", "Spin", "--field", "enabled", "--value", "false", "--save");
    var config = Ok("get", "--id", "圆环").GetProperty("data").GetProperty("components").GetProperty("Spin");
    Check(!config.GetProperty("enabled").GetBoolean() && config.GetProperty("fields").GetProperty("Speed").GetInt32() == 90, "Bad script fields");
    using (var loaded = GameProject.Open(project))
    {
        Check(loaded.Scene.Items[0].X == -1.7f && loaded.Scene.Items[0].Parameters["MoveSpeed"] == 6.25f, "Bad object fields");
        var surface = loaded.Scene.Items[1].Parameters;
        Check(surface["Metallic"] == 1 && surface["Roughness"] == .25f, "Bad material round trip");
        var result = SceneCommands.Execute(loaded, loaded.Scene, "set",
            JsonSerializer.SerializeToElement(new { id = "圆环", component = "Spin", field = "Speed", value = 24 }));
        Check(result.Updated!.Items[1].Components["Spin"]["Speed"] == 24 &&
            loaded.Scene.Items[1].Components["Spin"]["Speed"] == 90, "Mutation damaged undo state");
    }
    original = File.ReadAllText(scene);
    Check(Ok("step", "--frames", "60", "--x", "-1").GetProperty("data").GetProperty("frames").GetInt32() == 60, "Missing steps");
    Fail("step", "--frames", "-1");
    Fail("step", "--y", "2");
    Fail("validate", "--save");
    Fail("step", "--frames?", "30");
    Check(original == File.ReadAllText(scene), "Simulation saved scene");
    Ok("remove-component", "--id", "圆环", "--component", "Spin", "--save");
    Ok("validate");
    Ok("set", "--id", guid, "--field", "Name", "--value", "圆环", "--save");
    Fail("get", "--id", "圆环");
    Ok("get", "--id", guid);
    project = root.CreateSubdirectory("TypedGame").FullName;
    var plugin = Directory.CreateDirectory(Path.Combine(project, "Bin"));
    File.Copy(typeof(CliProbeModule).Assembly.Location, Path.Join(plugin.FullName, "TypedGame.dll"));
    File.WriteAllText(Path.Join(project, "Game.maxy"), """{"Name":"Typed","Module":"TypedGame","Scene":"Main.scene"}""");
    new Document([new Node("Target", "Point")]).Save(Path.Join(project, "Main.scene"));
    Ok("add-component", "--id", "Target", "--component", "CliProbe", "--save");
    foreach (var (key, value) in new[] { ("Count", "2147483647"), ("Label", "抛射体 01"), ("Visible", "false"), ("Offset", "1,0,-2.5") })
    {
        Ok("set", "--id", "Target", "--component", "CliProbe", "--field", key, "--value", value, "--save");
        var edited = Ok("get", "--id", "Target").GetProperty("data").GetProperty("components").GetProperty("CliProbe");
        Check(edited.GetProperty("typedFields").GetProperty(key).GetString() == value, $"CLI typed field {key}");
    }
    Fail("set", "--id", "Target", "--component", "CliProbe", "--field", "Count", "--value", "3.14", "--save");
    Ok("remove-component", "--id", "Target", "--component", "CliProbe", "--save");
    Ok("validate");
    Console.WriteLine("PASS typed CLI, including vector, exact Int32 and removal");
    Console.WriteLine("PASS CLI project, tree, object and component edits, dry run, validation, undo isolation, simulation");
}
finally { root.Delete(recursive: true); }

public sealed class CliProbeModule : IGameModule
{
    public Prefab[] Prefabs { get; } = [new("Point", "Point", 1, 1)];
    public string[] Scripts => [];
    public void Validate(Document scene) => scene.Validate();
    public IPlaySession Start(Document scene) => throw new NotSupportedException();
    public List<Maxy.Rendering.Vertex> Build(Document scene, IPlaySession? game, float time, bool preview) => [];
    public void Dispose() { }
}

public sealed class CliProbe : Behaviour
{
    public int Count;
    public bool Visible = true;
    public string Label = "";
    public System.Numerics.Vector3 Offset;
}
