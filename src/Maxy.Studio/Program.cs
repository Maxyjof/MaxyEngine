using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Maxy.Runtime;

namespace Maxy.Studio;

sealed class Program : Application
{
    public static readonly string Root = AppContext.BaseDirectory;


    public static string[] Args = [];
    public static Queue<string> VerifyQueue = new();
    [STAThread]
    public static int Main(string[] args)
    {
        Args = args;
        try
        {
            if (args is ["--new", var folder])
            {
                ProjectFiles.Create(Root, Path.GetFullPath(folder));
                return 0;
            }
            if (args is ["--export", var path])
            {
                using var project = GameProject.Open(path);
                ProjectFiles.Export(project, project.Scene, Root);
                return 0;
            }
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
        {
            int index = Array.IndexOf(Args, "--project");
            string manifest = index >= 0 ? Args[index + 1] : Projects().FirstOrDefault() ?? throw new FileNotFoundException("先执行 Publish.ps1 或传入 --project Game.maxy");
            if (Args.Contains("--verify-all"))
            {
                VerifyQueue = new Queue<string>(Projects().Where(p => !string.Equals(p, manifest, StringComparison.OrdinalIgnoreCase)));
                Args = [.. Args, "--verify"];
            }
            life.MainWindow = new Studio(GameProject.Open(manifest));
        }
        base.OnFrameworkInitializationCompleted();
    }
    public static IEnumerable<string> Projects()
    {
        var root = Path.Combine(Root, "Projects");
        return Directory.Exists(root) ? Directory.GetDirectories(root).OrderByDescending(d => File.Exists(Path.Combine(d, "Startup.project"))).ThenBy(d => d).Select(d => Path.Combine(d, "Game.maxy")).Where(File.Exists) : [];
    }
}
