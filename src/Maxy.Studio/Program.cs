using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using CubeRun;

namespace Maxy.Studio;

sealed class Program : Application
{
    public static readonly string Root = AppContext.BaseDirectory;
    public static readonly string FilePath = Path.Combine(Root, "Main.scene");
    public static bool Standalone => File.Exists(Path.Combine(Root, "player.mode")) || Args.Contains("--game");
    public static string[] Args = [];
    [STAThread]
    public static int Main(string[] args)
    {
        Args = args;
        try
        {
            return AppBuilder.Configure<Program>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception e)
        {
            File.WriteAllText(Path.Combine(Root, "Maxy-error.log"), e.ToString());
            return 1;
        }
    }
    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = ThemeVariant.Dark;
    }
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime life)
            life.MainWindow = new Studio(Scene.Load(FilePath));
        base.OnFrameworkInitializationCompleted();
    }

    // Only ship files listed by the publisher. Never include user files, saves or previous builds.
    public static string Export(Scene scene)
    {
        scene.Validate();
        var manifest = Path.Combine(Root, "runtime.txt");
        if (!File.Exists(manifest)) throw new IOException("请先运行 Publish.ps1 生成可打包版本");
        string folder = Path.Combine(Root, "Builds", "CubeRun-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
        Directory.CreateDirectory(folder);
        foreach (string name in File.ReadLines(manifest))
        {
            if (Path.GetFileName(name) != name || name is "" or "." or "..") throw new InvalidDataException(name);
            File.Copy(Path.Combine(Root, name), Path.Combine(folder, name == "Maxy.exe" ? "CubeRun.exe" : name));
        }
        scene.Save(Path.Combine(folder, "Main.scene"));
        File.WriteAllText(Path.Combine(folder, "player.mode"), "Cube Run");
        return folder;
    }
}
