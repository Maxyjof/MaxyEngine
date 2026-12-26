#:project ../src/Maxy.Runtime/Maxy.Runtime.csproj
#:property PublishAot=false
using System.Numerics;
using Maxy.Runtime;
using UI = Maxy.Runtime.GameUI;

// dotnet run -c Release --file tests/Verify-UiInstances.cs --artifacts-path work/ui-instances
static void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    Console.WriteLine("PASS " + name);
}

static void Reject(Action action, string name)
{
    try { action(); }
    catch (Exception e) when (e is ArgumentException or InvalidOperationException or InvalidDataException)
    {
        Console.WriteLine("PASS rejected " + name);
        return;
    }
    throw new Exception("Unexpectedly accepted " + name);
}

var temp = Directory.CreateTempSubdirectory("Maxy-UI-Instances-");
try
{
    var doc = new UiDocument
    {
        Panels = [new() { Id = "hud", Kind = UiKind.Panel }],
        Templates = [new()
        {
            Id = "card", Kind = UiKind.Panel,
            Children = [new() { Id = "fields", Kind = UiKind.Column, Children =
            [
                new() { Id = "value", Kind = UiKind.Label, Text = "100" },
                new() { Id = "heal", Kind = UiKind.Button, Text = "治疗" }
            ] }]
        }]
    };
    var reference = new UiNode { Kind = UiKind.Panel, Id = "hero", TemplateId = "card", X = 42 };
    var linked = doc with { Panels = [reference, reference with { Id = "ally", X = 84 }] };
    linked.Save(temp.FullName);
    var loaded = UiDocument.Load(temp.FullName)!.Build();
    var hero = loaded.Find<UI.Label>("hero/value")!;
    hero.Text = "23";
    Check(loaded.Find<UI.Label>("ally/value")?.Text == "100" && loaded.Find<UI.Panel>("ally")?.X == 84,
        "linked cards preserve local position and independent values after saving");
    Reject(() => (linked with { Templates = [] }).Build(), "missing template");
    Reject(() => (linked with { Templates = [doc.Templates[0], doc.Templates[0]] }).Build(), "duplicate template");
    Reject(() => (linked with { Templates = [reference] }).Build(), "nested template");
    Reject(() => (linked with { Panels = [reference with { Children = doc.Templates[0].Children }] }).Build(), "inline and linked children");
    Reject(() => (linked with { Panels = [reference with { Id = "hero/hp" }] }).Build(), "reserved path separator");
    doc.Save(temp.FullName);
    var game = new Game();
    var ui = new SessionUI(temp.FullName, game);
    var items = game.Instances;
    var original = ui.Current!;
    Check(game.Ready == 1 && items.Count == 0 && original.Panels.Count == 2, "static panels and code overlay only");
    var target = Guid.NewGuid();
    var first = items.Add("card", "A", target);
    items.Add("card", "B");
    var populated = ui.Current!;
    Check(first.WorldTarget == target && items.Count == 2 && populated.Panels.Count == 4, "add two cards and bind world target");
    Check(ReferenceEquals(ui.Current, populated) && !ReferenceEquals(original, populated), "cache until topology changes");
    var a = items.Find<UI.Label>("A", "value")!;
    var b = items.Find<UI.Label>("B", "value")!;
    a.Text = "12";
    Check(b.Text == "100" && ReferenceEquals(populated.Find<UI.Label>("A/value"), a), "independent nested control values");
    var old = items.Find<UI.Button>("A", "heal")!;
    old.Clicked();
    Check(game.Events.SequenceEqual(["A/heal"]) && game.Ready == 1, "scoped event without repeating static initialization");
    Reject(() => items.Add("card", "A"), "duplicate instance");
    Reject(() => items.Add("card", "hud"), "static ID conflict");
    Reject(() => items.Add("card", "code"), "code overlay conflict");
    foreach (var bad in new[] { "", "x/y", " x", "x\tq", new string('x', 129) })
        Reject(() => items.Add("card", bad), "malformed instance ID");
    Check(items.Count == 2 && ReferenceEquals(ui.Current, populated), "failed additions preserve the layout");
    Check(items.Remove("A") && !items.Remove("A") && ui.Current!.Find<UI.Button>("A/heal") == null,
        "remove one card");
    items.Add("card", "A");
    old.Clicked();
    Check(items.Find<UI.Label>("A", "value")?.Text == "100" && game.Events.Count == 1, "reused ID has fresh state and no stale callback");
    Check(ui.Current!.Panels[1].Id == "B" && ReferenceEquals(items.Find<UI.Label>("B", "value"), b), "retained card and insertion order");
    game.Interface = new(new UI.Panel(UI.Anchor.Center, new UI.Label("collision") { Id = "A/value" }));
    Reject(() => _ = ui.Current, "replacement overlay collision");
    game.Interface = new();
    Check(ui.Current!.Panels.Count == 3, "overlay replacement recovers");
    var fresh = items.Find<UI.Button>("A", "heal")!;
    fresh.Clicked();
    items.Clear();
    fresh.Clicked();
    Check(game.Events.Count == 2 && items.Count == 0 && ui.Current!.Panels.Single().Id == "hud", "clear detaches all cards");
}
finally { temp.Delete(true); }

sealed class Game : IPlaySession, IUiController, IGameUI
{
    public UI.Root Interface { get; set; } = new(new UI.Panel(UI.Anchor.TopRight, new UI.Label("code") { Id = "code" }));
    public UiInstances Instances { get; private set; } = null!;
    public int Ready { get; private set; }
    public List<string> Events { get; } = [];
    public void OnUiReady(UI.Root root) => Ready++;
    public void OnUiTemplates(UiInstances instances) => Instances = instances;
    public void OnUiEvent(string id, UI.Element element) => Events.Add(id);
    public string Hud => "";
    public string Hint => "";
    public string? Result => null;
    public void Step(Vector2 input) { }
    public void Dispose() { }
}
