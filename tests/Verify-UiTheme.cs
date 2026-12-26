#:project ../src/Maxy.Runtime/Maxy.Runtime.csproj
#:property PublishAot=false
using Maxy.Runtime;
using UI = Maxy.Runtime.GameUI;

static void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    Console.WriteLine("PASS " + name);
}

var title = new UiStyle { Id = "title", Kind = UiKind.Label, FontSize = 16 };
var body = new UiStyle { Id = "body", Kind = UiKind.Label, Color = "#BBCDEF" };
var card = new UiStyle { Id = "card", Kind = UiKind.Panel, Radius = 4 };
var source = new UiDocument
{
    Styles = [title, body, card],
    Panels = [new() { Kind = UiKind.Panel, Id = "hud", Style = "card", Children =
    [
        new() { Kind = UiKind.Label, Id = "heading", Style = "title", Text = "指南" },
        new() { Kind = UiKind.Label, Id = "caption", Style = "body" }
    ] }],
    Templates = [new() { Kind = UiKind.Panel, Id = "entry", Style = "card" }]
};
var night = new UiTheme("夜间", [title with { Color = "#FFD188" }, card with { Radius = 12 }]);
var large = new UiTheme("大字", [title with { FontSize = 24, Bold = true }], "夜间");
var child = new UiTheme("child", [], "大字");
var view = UiTheme.Apply(source, "child", child, large, night);
var root = view.Build();
Check(root.Find<UI.Panel>("hud")?.Radius == 12, "inherit grandparent panel style");
Check(root.Find<UI.Label>("heading") is { Text: "指南", FontSize: 24, Bold: true } heading &&
    heading.Color == title.Color, "nearest full style wins");
Check(root.Find<UI.Label>("caption")?.Color == body.Color, "base fallback");
Check(view.Instantiate("entry", "example").Radius == 12, "template inherits resolved style");
Check(source.Build().Find<UI.Panel>("hud")?.Radius == 4 && source.Styles[0] == title, "base unchanged");
Check(UiTheme.Apply(source, night.Id, large, night).Build().Find<UI.Label>("heading")?.Color == "#FFD188",
    "changing themes starts from base");
var dir = Directory.CreateTempSubdirectory("MaxyTheme-");
try
{
    view.Save(dir.FullName);
    Check(UiDocument.Load(dir.FullName)!.Build().Find<UI.Label>("heading")?.FontSize == 24, "resolved layout round trip");
}
finally {dir.Delete(true);}

void Reject(string name, params UiTheme[] others)
{
    try { UiTheme.Apply(source, night.Id, [night, ..others]); }
    catch (InvalidDataException) { Console.WriteLine("PASS rejected " + name); return; }
    throw new Exception("accepted " + name);
}
Reject("duplicate ID", night);
Reject("missing parent in unselected branch", child);
Reject("self cycle", child with { Parent = "child" });
Reject("mutual cycle", child, large with { Parent = "child" });
Reject("kind mismatch", large with { Styles = [card with { Id = "title" }] });
Reject("unregistered slot", large with { Styles = [title with { Id = "Title" }] });
Reject("invalid value", large with { Styles = [title with { Color = "#123" }] });
Reject("duplicate slot", large with { Styles = [title, title] });
Reject("missing style table", large with { Styles = null! });
Reject("empty name", large with { Id = " " });
try { UiTheme.Apply(source, "missing", night); throw new Exception("accepted missing selection"); }
catch (InvalidDataException) { Console.WriteLine("PASS rejected missing selection"); }
