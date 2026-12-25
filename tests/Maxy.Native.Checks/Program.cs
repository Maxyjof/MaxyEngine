using System.Numerics;
using System.Runtime.CompilerServices;
using Maxy.Runtime;

if (args.Contains("--native") && RuntimeFeature.IsDynamicCodeSupported)
    throw new Exception("Test requires a native host");
using var game = GameProject.OpenStatic<Sandbox.GameModule>(AppContext.BaseDirectory, "Sandbox");
var module = game.Module;
var dir = Directory.CreateTempSubdirectory("MaxyChecks-");
var path = Path.Combine(dir.FullName, "copy.scene");
try
{
    var gallery = game.Scene;
    if (gallery.Items.Any(n => n.Components.Count != 0)) throw new Exception("Unwanted sample behaviour");
    var index = Array.FindIndex(gallery.Items, n => n.Kind == "Torus");
    var ring = gallery.Items[index];
    gallery.Items[index] = ring with { Components = new() { ["Spin"] = new() { ["Speed"] = 30 } } };
    gallery.Save(path);
    var restored = Document.Load(path, module);
    var settings = new BuildSettings { Backend = BuildBackend.NativeAot, WindowTitle = "原生检查" };
    settings.Save(dir.FullName);
    if (BuildSettings.Load(dir.FullName) != settings) throw new Exception("Settings roundtrip");
    using var run = Playback.Start(module, restored);
    var initial = Playback.Build(module, restored, run, 0).ToArray();
    for (int i = 0; i < 60; i++) run.Step(Vector2.Zero);
    var result = Playback.Build(module, restored, run, 1);
    if (initial.Length != result.Count || initial.SequenceEqual(result)) throw new Exception("Static script did not affect geometry");
    Console.WriteLine($"PASS dynamicCode={RuntimeFeature.IsDynamicCodeSupported} generated JSON, static component registration, 60 ticks, {result.Count} vertices");
}
finally
{
    File.Delete(path);
    File.Delete(Path.Combine(dir.FullName, "ProjectSettings.json"));
    dir.Delete();
}
