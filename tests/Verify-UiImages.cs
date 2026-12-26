#:project ../src/Maxy.Runtime/Maxy.Runtime.csproj
#:property PublishAot=false
using Maxy.Runtime;
using UI = Maxy.Runtime.GameUI;

// dotnet run -c Release --file tests/Verify-UiImages.cs --artifacts-path work/ui-image-tests
static void Check(bool ok, string what)
{
    if (!ok) throw new Exception(what);
    Console.WriteLine($"PASS {what}");
}

static void Reject(Action action, string what)
{
    try { action(); }
    catch (Exception ex) when (ex is IOException or InvalidDataException)
    {
        Console.WriteLine($"PASS rejected {what}");
        return;
    }
    throw new Exception($"Unexpectedly accepted {what}");
}

var temp = Directory.CreateTempSubdirectory("Maxy-UiImages-");
try
{
    var root = temp.FullName;
    var bytes = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAkAAAAJCAIAAABv85FHAAAAFElEQVR4nGOMP7+HAQdgwiUxTOQA6A4B/Estka0AAAAASUVORK5CYII=");
    var source = temp.CreateSubdirectory("UI/icons").FullName;
    File.WriteAllBytes(Path.Combine(source, "card.png"), bytes);
    File.WriteAllBytes(Path.Combine(source, "unused.png"), bytes);
    var picture = new UiNode { Id = "card", Kind = UiKind.Image, ImagePath = "UI/icons/card.png", Slice = 4 };
    var viewport = new UiNode { Id = "scroll", Kind = UiKind.Scroll, Height = 120, Children = [picture] };
    var doc = new UiDocument
    {
        Panels = [new() { Id = "hud", Kind = UiKind.Panel, Children = [viewport] }],
        Templates = [new() { Id = "copy", Kind = UiKind.Panel, Children = [picture with { Slice = 0 }] }]
    };
    doc.Save(root);
    var loaded = UiDocument.Load(root)!;
    var ui = loaded.Build();
    Check(ui.Find<UI.Scroll>("scroll") is { Height: 120, Children.Count: 1 }, "scroll retains children and extent");
    Check(ui.Find<UI.Image>("card") is { ImagePath: "UI/icons/card.png", Slice: 4 }, "nine-slice image round trip");
    UiImages.ValidateAssets(root, loaded);
    var destination = temp.CreateSubdirectory("export").FullName;
    UiImages.CopyAssets(root, destination, loaded);
    var output = Path.Combine(destination, "UI/icons/card.png");
    Check(File.ReadAllBytes(output).SequenceEqual(bytes) &&
          Directory.EnumerateFiles(destination, "*", SearchOption.AllDirectories).Count() == 1, "only referenced PNG copied once");
    Reject(() => UiImages.CopyAssets(root, destination, loaded), "overwrite");
    foreach (var path in new[] { "../UI/icon.png", "UI/../card.png", "C:/icon.png", "UI//icon.png", "UI/a:icon.png", @"UI/a\icon.png", "UI/icon.jpg" })
        Reject(() => UiImages.Validate(picture with { ImagePath = path }), path);
    Reject(() => UiImages.Open(root, picture.ImagePath, 5).Dispose(), "slice consumes center");
    Reject(() => UiImages.Open(root, "UI/missing.png", 0).Dispose(), "missing asset");
    File.WriteAllText(output, "bad png");
    Reject(() => UiImages.Open(destination, picture.ImagePath, 0).Dispose(), "truncated PNG");
}
finally { temp.Delete(true); }
