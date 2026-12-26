#:project ../src/Maxy.Runtime/Maxy.Runtime.csproj
#:property PublishAot=false
using System.Numerics;
using Maxy.Runtime;
using UI = Maxy.Runtime.GameUI;

// dotnet run -c Release --file tests/Verify-UiDocument.cs --artifacts-path work/ui-tests
// Optionally pass -- src/Maxy.Studio/bin/Release/net10.0/win-x64 for real template and export checks.
var temp = Directory.CreateTempSubdirectory("Maxy-UI-");
var root = temp.CreateSubdirectory("test").FullName;
var path = Path.Combine(root, UiDocument.FileName);
static void Check(bool condition, string name)
{
    if (!condition) throw new Exception(name);
    Console.WriteLine("PASS " + name);
}
static void Reject(Action action, string name)
{
    try { action(); }
    catch (InvalidDataException) { Console.WriteLine("PASS rejected " + name); return; }
    throw new Exception("Unexpectedly accepted " + name);
}

try
{
    Check(new SessionUI(root, new Session()).Current == null, "no layout and no code leaves game empty");
    var code = new Overlay();
    Check(ReferenceEquals(new SessionUI(root, code).Current, code.Interface), "standalone C# UI unchanged");
    var score = new UiNode { Kind = UiKind.Label, Id = "score", Text = "星星", FontSize = 19, Bold = true };
    var row = new UiNode { Kind = UiKind.Row, Children = [score, new() { Id = "add", Kind = UiKind.Button, Text = "+" }] };
    var panel = new UiNode
    {
        Kind = UiKind.Panel, Id = "bar", Anchor = UI.Anchor.BottomRight, X = -17, Y = -9, Width = 360,
        Children =
        [
            row,
            new() { Kind = UiKind.Column, Children =
            [
                new() { Kind = UiKind.Input, Id = "field", Text = "阿澄" },
                new() { Kind = UiKind.Dropdown, Id = "list", Options = ["甲", "乙"], Index = 1 },
                new() { Kind = UiKind.Slider, Id = "speed", Min = -10, Max = 20, Value = 0 },
                new() { Kind = UiKind.Progress, Id = "barValue", Value = 12 },
                new() { Kind = UiKind.Toggle, Id = "hint", Checked = true }
            ]}
        ]
    };
    var doc = new UiDocument { Panels = [panel] };
    doc.Save(root);
    var restored = UiDocument.Load(root)!;
    Check(File.ReadAllText(path).Contains("阿澄"), "readable UTF-8 labels");
    Check(restored.Panels[0].Children[0].Id == row.Id, "stable ID after round trip");
    var session = new SessionUI(root, code);
    var ui = session.Current!;
    Check(ReferenceEquals(ui, session.Current) && ui.Panels.Count == 2 &&
        ui.Panels[0] is { Anchor: UI.Anchor.BottomRight, Width: 360, X: -17, Y: -9 }, "anchored layout and C# overlay cached");
    Check(ui.Find<UI.Button>("score") == null && ui.Find<UI.Label>("score") is { Bold: true, FontSize: 19 }, "typed lookup");
    ui.Find<UI.Button>("add")!.Clicked();
    Check(ui.Find<UI.Label>("score")!.Text == "1", "click updates label through controller");
    var input = ui.Find<UI.Input>("field")!;
    input.Value = "新名称";
    input.Changed!(input.Value);
    Check(code.Last == "field" && ReferenceEquals(code.LastElement, input), "value event receives correct instance");
    code.Interface = new UI.Root();
    Check(!ReferenceEquals(session.Current, ui) && session.Current!.Panels.Count == 1 &&
        session.Current.Find<UI.Input>("field")?.Value == "新名称", "retained layout input after overlay replacement");

    void Invalid(UiNode node, string reason) => Reject(() => new UiDocument
        { Panels = [panel with { Children = [node] }] }.Save(root), reason);
    Invalid(score with { Id = panel.Id }, "duplicate ID");
    Invalid(score with { Children = [row] }, "leaf children");
    Invalid(panel with { Id = "nested" }, "nested panel");
    Invalid(score with { Color = "blue" }, "invalid color");
    Invalid(score with { Width = double.NaN }, "nonfinite width");
    Invalid(score with { Kind = UiKind.Slider, Min = 5, Max = 5 }, "empty slider range");
    Invalid(score with { Kind = UiKind.Dropdown, Options = [] }, "empty dropdown");
    Invalid(score with { Kind = UiKind.Progress, Value = -1 }, "negative progress");
    var nested = row;
    for (int i = 0; i < 25; i++) nested = new() { Kind = UiKind.Row, Children = [nested] };
    Invalid(nested, "depth limit");
    Check(UiDocument.Load(root)!.Panels[0].Id == "bar" && !Directory.EnumerateFiles(root, "*.tmp").Any(),
        "invalid saves leave previous layout intact");
    File.WriteAllText(path, """{"Panels":[{"Kind":"Panel"}]}""");
    Reject(() => UiDocument.Load(root), "missing ID");
    File.WriteAllText(path, """{"Panels":[],"Panels":[]}""");
    Reject(() => UiDocument.Load(root), "duplicate JSON keys");
    File.WriteAllText(path, """{"Panels":[{"Id":"p","Kind":"Panel"}]}""");
    Check(UiDocument.Load(root)!.Build().Panels[0].Visible, "omitted optional fields use defaults");

    if (args.Length == 1)
    {
        var app = temp.CreateSubdirectory("app").FullName;
        var project = temp.CreateSubdirectory("sample").FullName;
        var hosts = Directory.CreateDirectory(Path.Combine(app, "Players", "Core"));
        const string player = "Maxy.Player.exe";
        File.Copy(Path.Combine(args[0], "Players", "Core", player), Path.Combine(hosts.FullName, player));
        using var game = GameProject.Open(ProjectFiles.Create(args[0], project));
        var first = ProjectFiles.Export(game, game.Scene, app);
        Check(UiDocument.Load(Path.GetDirectoryName(first)!) == null, "no synthetic UI on export");
        doc.Save(project);
        var second = ProjectFiles.Export(game, game.Scene, app);
        Check(UiDocument.Load(Path.GetDirectoryName(second)!)!.Build().Find<UI.Button>("add") != null,
            "layout exported alongside actual project");
        File.WriteAllText(Path.Combine(project, UiDocument.FileName), "{");
        Reject(() => ProjectFiles.Export(game, game.Scene, app), "malformed layout export");
    }
}
finally { temp.Delete(true); }

class Session : IPlaySession
{
    public string Hud => "";
    public string Hint => "";
    public string? Result => null;
    public void Step(Vector2 input) { }
    public void Dispose() { }
}

sealed class Overlay : Session, IGameUI, IUiController
{
    public UI.Root Interface { get; set; } = new(new UI.Panel(UI.Anchor.TopCenter, new UI.Label("overlay")));
    public string Last { get; private set; } = "";
    public UI.Element? LastElement { get; private set; }
    UI.Label? label;
    int count;
    public void OnUiReady(UI.Root root) => label = root.Find<UI.Label>("score");
    public void OnUiEvent(string id, UI.Element element)
    {
        Last = id;
        LastElement = element;
        if (id == "add") label!.Text = (++count).ToString();
    }
}
