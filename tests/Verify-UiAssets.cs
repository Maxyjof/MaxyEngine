#:project ../src/Maxy.Runtime/Maxy.Runtime.csproj
#:property PublishAot=false
using Maxy.Runtime;
using UI = Maxy.Runtime.GameUI;

static void Check(bool condition, string name)
{
    if (!condition) throw new Exception(name);
    Console.WriteLine("PASS " + name);
}
static void Reject(Action action, string name)
{
    try { action(); }
    catch (InvalidDataException) { Console.WriteLine("PASS rejected " + name); return; }
    throw new Exception("Accepted " + name);
}

var temp = Directory.CreateTempSubdirectory("Maxy-UIAssets-");
try
{
    var root = temp.FullName;
    Check(UiDocument.LoadProject(root) == null, "no UI");
    var guide = new UiDocument
    {
        Styles = [new() { Id = "s", Kind = UiKind.Label, FontSize = 20 }],
        Panels = [new UiNode { Kind = UiKind.Panel, Id = "guide", FadeMs = 120, Children =
            [new() { Kind = UiKind.Label, Id = "title", Style = "s" }] }]
    };
    guide.Save(root, "Guide.ui.json");
    var only = UiDocument.LoadProject(root)!.Build();
    Check(only.Find<UI.Label>("title")!.FontSize == 20 && only.Panels[0].FadeMs == 120, "secondary only and style");
    var primary = new UiDocument { Panels = [new() { Id = "main", Kind = UiKind.Panel }] };
    primary.Save(root);
    var merged = UiDocument.LoadProject(root)!;
    Check(merged.Panels.Select(p => p.Id).SequenceEqual(["main","guide"]), "main before secondary");
    Reject(() => UiDocument.LoadProject(root, "Guide.ui.json", primary), "conflicting IDs");
    Check(UiDocument.Load(root, "Guide.ui.json")!.Panels[0].Id == "guide", "draft check does not write");
    foreach (var bad in new[] { "../x.ui.json", "C:/x.ui.json", "x.json", ".ui.json", "nested/x.ui.json" })
        Reject(() => guide.Save(root, bad), bad);
    Reject(() => (guide with { Styles = [] }).Build(), "missing style");
    Reject(() => (guide with { Styles = [guide.Styles[0] with { Kind = UiKind.Panel }] }).Build(), "style mismatch");
    Reject(() => (guide with { Styles = [guide.Styles[0], guide.Styles[0]] }).Build(), "duplicate style");
    Reject(() => (guide with { Panels = [guide.Panels[0] with { FadeMs = -1 }] }).Build(), "negative duration");
    var sample = UiDocument.LoadProject("samples/UIAssets")!;
    var sampleView = sample.Build();
    Check(sampleView.Find<UI.Scroll>("routes")?.Children.Count == 8 &&
        sampleView.Find<UI.Image>("banner") != null && sampleView.Find<UI.Button>("openGuide") != null, "two-file sample");
    UiImages.ValidateAssets("samples/UIAssets", sample);
    Check(sampleView.Find<UI.Label>("guideTitle")!.Color == "#8BE5D5", "omitted style background uses default");
}
finally { temp.Delete(true); }
