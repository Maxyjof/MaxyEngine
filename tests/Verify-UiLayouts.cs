#:project ../src/Maxy.Runtime/Maxy.Runtime.csproj
#:property PublishAot=false
using System.Numerics;
using Maxy.Runtime;
using UI = Maxy.Runtime.GameUI;

static void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    Console.WriteLine("PASS " + name);
}
static void Reject<T>(Action action, string name) where T : Exception
{
    try { action(); }
    catch (T) { Console.WriteLine("PASS rejected " + name); return; }
    throw new Exception("Unexpectedly accepted " + name);
}
static UiDocument Layout(string id, params UiNode[] children) => new()
{
    Panels = [new() { Id = id, Kind = UiKind.Panel, Children = children }]
};
var temp = Directory.CreateTempSubdirectory("Maxy-Layouts-");
try
{
    var root = temp.CreateSubdirectory("test").FullName;
    var guide = Layout("guide", new UiNode { Id = "close", Kind = UiKind.Button });
    guide.Save(root, "Guide.lazy.ui.json");
    guide.Save(root, "Other.lazy.ui.json");
    File.WriteAllText(Path.Combine(root, "UI", "Bad.lazy.ui.json"), "{");
    var game = new Session();
    var ui = new SessionUI(root, game);
    var layouts = game.Layouts;
    Check(ui.Current == null && layouts.Available.Count == 3, "no startup parsing");
    Reject<KeyNotFoundException>(() => layouts.Load("../Guide"), "traversal");
    Reject<InvalidDataException>(() => layouts.Load("Bad"), "invalid deferred document");
    var view = layouts.Load("guide");
    var button = view.Find<UI.Button>("close")!;
    Check(layouts.IsLoaded("Guide") && layouts.Load("Guide") == view && ui.Current!.Find<UI.Button>("close") == button, "one active view");
    Reject<InvalidOperationException>(() => layouts.Load("Other"), "active conflict");
    button.Clicked();
    Check(layouts.Unload("Guide") && !layouts.Unload("Guide") && ui.Current == null, "detached");
    button.Clicked();
    Check(game.Count == 1 && layouts.Load("Guide") != view, "stale callbacks and fresh reload");
    var catalogue = new Session();
    var catalogueUI = new SessionUI("samples/UIAssets", catalogue);
    var lazy = catalogue.Layouts;
    Reject<InvalidDataException>(() => lazy.LoadThemed("Catalogue", "missing"), "bad theme");
    Check(!lazy.IsLoaded("Catalogue") && catalogueUI.Current!.Find<UI.Label>("selection") == null, "failed theme is atomic");
    var title = new UiStyle(FontSize: 21) { Id = "catalogueTitle", Kind = UiKind.Label };
    var themed = lazy.LoadThemed("Catalogue", "child", new UiTheme("base", [title]), new UiTheme("child", [], "base"));
    Check(themed.Find<UI.Label>("selection")?.FontSize == 21 && lazy.Load("Catalogue") == themed, "inherit and retain");
    Check(lazy.Unload("Catalogue") && lazy.Load("Catalogue").Find<UI.Label>("selection")?.FontSize == 16, "reload original theme");
    var main = Layout("hud") with { Templates = [new() { Id = "card", Kind = UiKind.Panel }] };
    main.Save(root);
    Layout("hud").Save(root, "Static.lazy.ui.json");
    var overlay = new Overlay();
    var mixed = new SessionUI(root, overlay);
    Reject<InvalidOperationException>(() => overlay.Layouts.Load("Static"), "static collision");
    overlay.Instances.Add("card", "guide");
    Reject<InvalidOperationException>(() => overlay.Layouts.Load("Guide"), "instance collision");
    overlay.Instances.Clear();
    overlay.Interface = guide.Build();
    Reject<InvalidOperationException>(() => overlay.Layouts.Load("Guide"), "overlay collision");
    overlay.Interface = new();
    overlay.Layouts.Load("Guide");
    Reject<InvalidOperationException>(() => overlay.Instances.Add("card", "guide"), "late instance collision");
    overlay.Interface = guide.Build();
    Reject<InvalidOperationException>(() => _ = mixed.Current, "late overlay collision");

    if (args.Length == 1)
    {
        var app = temp.CreateSubdirectory("app").FullName;
        var project = temp.CreateSubdirectory("sample").FullName;
        var hosts = Directory.CreateDirectory(Path.Combine(app, "Players", "Core"));
        const string player = "Maxy.Player.exe";
        File.Copy(Path.Combine(args[0], "Players", "Core", player), Path.Combine(hosts.FullName, player));
        using var sample = GameProject.Open(ProjectFiles.Create(args[0], project));
        var shared = new UiNode { Kind = UiKind.Image, ImagePath = "UI/frame.png" };
        Layout("hud", shared).Save(project);
        Layout("guide", shared with { Id = "image" }, new UiNode { Kind = UiKind.Image, ImagePath = "UI/coast.png" })
            .Save(project, "Guide.lazy.ui.json");
        foreach (var name in new[] { "frame.png", "coast.png" })
            File.Copy("samples/UIAssets/UI/" + name, Path.Combine(project, "UI", name));
        File.Copy("samples/UIAssets/UI/frame.png", Path.Combine(project, "UI", "unused.png"));
        var folder = Path.GetDirectoryName(ProjectFiles.Export(sample, sample.Scene, app))!;
        var manifest = File.ReadAllLines(Path.Combine(folder, "Packages.txt"));
        Check(manifest.Count(s => s == "UI/frame.png") == 1 && manifest.Contains("UI/Guide.lazy.ui.json") &&
            !File.Exists(Path.Combine(folder, "UI", "unused.png")), "image deduplication and manifest");
        var exported = new Session();
        var live = new SessionUI(folder, exported);
        exported.Layouts.Load("Guide");
        Check(live.Current!.Panels.Count == 2, "export reloads with deferred images");
        Layout("hud").Save(project, "Bad.lazy.ui.json");
        Reject<InvalidDataException>(() => ProjectFiles.Export(sample, sample.Scene, app), "export conflict");
    }
}
finally { temp.Delete(true); }

class Session : IPlaySession, IUiController
{
    public string Hud => "";
    public string Hint => "";
    public string? Result => null;
    public void Step(Vector2 input) { }
    public void Dispose() { }
    public UiLayouts Layouts { get; private set; } = null!;
    public UiInstances Instances { get; private set; } = null!;
    public int Count { get; private set; }
    public void OnUiLayouts(UiLayouts layouts) => Layouts = layouts;
    public void OnUiTemplates(UiInstances instances) => Instances = instances;
    public void OnUiEvent(string id, UI.Element element) => Count++;
}
sealed class Overlay : Session, IGameUI
{
    public UI.Root Interface { get; set; } = new();
}
