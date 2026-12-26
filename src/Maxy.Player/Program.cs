using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Maxy.Runtime;

namespace Maxy.Player;

sealed class Program : Application
{
    private static string manifest = Path.Combine(AppContext.BaseDirectory, "Game.maxy");
    private static PlayerOptions options = null!;
    private static GameProject? project;

    [STAThread]
    public static int Main(string[] args)
    {
        try
        {
            options = new PlayerOptions(args);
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

    public override void Initialize()
    {
        Styles.Add(new Avalonia.Themes.Fluent.FluentTheme());
        RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime life && project != null)
            life.MainWindow = new GameWindow(project, options);
        base.OnFrameworkInitializationCompleted();
    }
}

sealed class PlayerOptions
{
    public bool Verify { get; }
    public string? VerifySurface { get; }
    public string? VerificationDirectory { get; }
#if MAXY_NETWORK
    public NetworkOptions? Network { get; }
#endif
#if MAXY_WEB
    public DebugWebOptions? Debug { get; }
#endif

    public PlayerOptions(string[] args)
    {
        Verify = args.Contains("--verify");
        int surface = Array.IndexOf(args, "--verify-surface");
        if (surface >= 0)
        {
            if (!Verify || surface + 1 >= args.Length) throw new ArgumentException("Expected --verify --verify-surface <button-id>");
            VerifySurface = args[surface + 1];
        }
#if MAXY_NETWORK
        Network = NetworkOptions.Parse(args);
        VerificationDirectory = Network?.Verification;
#else
        if (args.Any(a => a is "--join" or "--room" or "--port" or "--players" or "--player-index" or
            "--latency" or "--loss" or "--expect-players" or "--ready" or "--parent-pid" or "--verify-dir"))
            throw new NotSupportedException("此构建未包含联机功能。请启用联机模块后重新导出。");
#endif
#if MAXY_WEB
        Debug = DebugWebOptions.Parse(args);
#else
        if (args.Any(a => a is "--debug-web" or "--debug-lan" or "--debug-port"))
            throw new NotSupportedException("此构建未包含网页调试。请启用网页调试模块后重新导出。");
#endif
    }
}
