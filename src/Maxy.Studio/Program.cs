using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Maxy.Runtime;

namespace Maxy.Studio;

sealed partial class Program : Application
{
    public static readonly string Root = AppContext.BaseDirectory;


    public static string[] Args = [];
    public static Queue<string> VerifyQueue = new();
    [STAThread]
    public static int Main(string[] args)
    {
        Args = args.Contains("--verify-network") ? [..args, "--verify"] : args;
        try
        {
            if (args is ["--new", var folder])
            {
                Remember(ProjectFiles.Create(Root, Path.GetFullPath(folder)));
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
        EditorTheme.Install(this);
        Studio.InstallHelp(this);
        RequestedThemeVariant = ThemeVariant.Dark;
    }
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime life)
        {
            int index = Array.IndexOf(Args, "--project");
            if (Args is ["--verify-iteration"])
            {
                var root = Path.Combine(Root, "Verification", "Iteration", Guid.NewGuid().ToString("N"));
                var studio = new Studio(GameProject.Open(ProjectFiles.Create(Root, root)));
                life.MainWindow = studio;
                studio.Opened += (_, _) => studio.VerifyIteration();
            }
            else if (index < 0 && !Args.Contains("--verify") && !Args.Contains("--verify-all"))
                life.MainWindow = new Studio.Welcome();
            else
            {
                string manifest = index >= 0 ? Args[index + 1] : Projects().FirstOrDefault() ?? throw new FileNotFoundException("先执行 Develop.ps1 或传入 --project Game.maxy");
                if (Args.Contains("--verify-all"))
                {
                    VerifyQueue = new Queue<string>(Projects().Where(p => !string.Equals(p, manifest, StringComparison.OrdinalIgnoreCase)));
                    Args = [.. Args, "--verify"];
                }
                var opened = GameProject.Open(manifest);
                life.MainWindow = new Studio(opened);
                Remember(opened.Manifest);
            }
        }
        base.OnFrameworkInitializationCompleted();
    }
    public static IEnumerable<string> Projects()
    {
        var root = Path.Combine(Root, "Projects");
        return Directory.Exists(root) ? Directory.GetDirectories(root).OrderByDescending(d => File.Exists(Path.Combine(d, "Startup.project"))).ThenBy(d => d).Select(d => Path.Combine(d, "Game.maxy")).Where(File.Exists) : [];
    }
}
