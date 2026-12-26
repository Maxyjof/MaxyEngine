using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Maxy.Runtime;

namespace Maxy.Player;

sealed class Program : Application
{
    private static string manifest = Path.Combine(AppContext.BaseDirectory, "Game.maxy");
    private static bool verify;
    private static NetworkOptions? network;
    private static DebugWebOptions? debug;
    private static GameProject? project;

    [STAThread]
    public static int Main(string[] args)
    {
        try
        {
            verify = args.Contains("--verify");
            network = NetworkOptions.Parse(args);
            debug = DebugWebOptions.Parse(args);
            int i = Array.IndexOf(args, "--project");
            if (i >= 0)
            {
                if (i + 1 >= args.Length) throw new ArgumentException("--project expects a path to Game.maxy.");
                string path = Path.GetFullPath(args[i + 1]);
                manifest = Directory.Exists(path) ? Path.Combine(path, "Game.maxy") : path;
            }
            using var opened = GameProject.Open(manifest);
            project = opened;
            return AppBuilder.Configure<Program>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            var log = Path.Combine(AppContext.BaseDirectory, "Maxy.Player-error.log");
            try { File.WriteAllText(log, ex.ToString()); }
            catch (IOException) { Console.Error.WriteLine(ex); }
            catch (UnauthorizedAccessException) { Console.Error.WriteLine(ex); }
            return 1;
        }
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime life && project != null)
            life.MainWindow = new GameWindow(project, verify ? network?.Verification ?? project.Root : null, network, debug);
        base.OnFrameworkInitializationCompleted();
    }
}
