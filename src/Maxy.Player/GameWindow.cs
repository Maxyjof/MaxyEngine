using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using System.Runtime.InteropServices;
using Maxy.Runtime;
using System.Diagnostics;
using System.Numerics;
using System.Text.Json;

namespace Maxy.Player;

sealed class GameWindow : Window
{
    private const double FixedStep = 1d / 60;
    private const int WarmupFrames = 10;
    private const int SampleFrames = 90;
    private readonly GameProject project;
    private readonly string? verifyDirectory;
    private readonly GameSurface surface;
    private readonly TextBlock hud = Label(16), hint = Label(13), message = Label(22);
    private readonly Border popup;
    private readonly HashSet<Key> keys = [];
    private readonly BuildSettings settings;
    private bool preciseTimer, closed;

    [DllImport("winmm.dll")]
    private static extern uint timeBeginPeriod(uint milliseconds);
    [DllImport("winmm.dll")]
    private static extern uint timeEndPeriod(uint milliseconds);
    private readonly Stopwatch clock = new();
    private readonly List<double> rendering = new(SampleFrames), intervals = new(SampleFrames);
    private IPlaySession play;
    private double lastTick, accumulator;
    private int steps, rendered, inputSteps;
    private bool paused;
    private readonly DebugInspection? inspection;
    private readonly DebugWebHost? debugHost;
    private readonly NetworkSession? network;
    private double nextParentCheck;
    private double? verificationFinished;
    private Size drawnSize;

    public GameWindow(GameProject game, string? verifyDirectory, NetworkOptions? options, DebugWebOptions? debug)
    {
        project = game;
        this.verifyDirectory = verifyDirectory;
        settings = BuildSettings.Load(game.Root);
        settings.EnsureSupported();
        if (options != null)
            settings = settings with { RunInBackground = true, Fullscreen = false, ShowHud = true, ShowHints = true };
        surface = new(settings);
        CanResize = settings.Resizable;
        Title = string.IsNullOrWhiteSpace(settings.WindowTitle) ? game.Name : settings.WindowTitle;
        Width = settings.Width;
        Height = settings.Height;
        if (settings.Fullscreen) WindowState = WindowState.FullScreen;
        MinWidth = 640;
        MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Brush.Parse("#131B2B");
        if (debug != null)
        {
            inspection = new(game, () => play!, () => paused, SetPaused, scene =>
            {
                surface.DebugScene = scene;
                drawnSize = default;
            });
            inspection.Log("info", "已启动真机调试");
            Title += "    /    F8 调试码";
        }
        if (options == null)
            play = Playback.Start(game.Module, game.Scene, inspection == null ? null : inspection.ScriptMessage);
        else
        {
            options.Arrange(this);
            Title = $"{Title}    /    {options.Room}    ·    客户端 {options.Index}";
            network = new NetworkSession(game, options);
            play = network;
            hud.FontSize = 14;
            hint.FontSize = 12;
            message.FontSize = 16;
        }
        popup = Overlay(message, VerticalAlignment.Center);
        popup.IsVisible = false;
        var layout = new Grid { Children = { surface } };
        if (settings.ShowHud) layout.Children.Add(Overlay(hud, VerticalAlignment.Top));
        if (settings.ShowHud && settings.ShowHints) layout.Children.Add(Overlay(hint, VerticalAlignment.Bottom));
        layout.Children.Add(popup);
        Border? pairing = null;
        if (debug != null)
        {
            debugHost = new(debug, inspection!);
            var code = Label(16);
            code.Text = debugHost.Instructions;
            pairing = Overlay(code, VerticalAlignment.Center);
            pairing.IsVisible = false;
            layout.Children.Add(pairing);
        }
        Content = layout;
        KeyDown += (_, e) =>
        {
            if (!keys.Add(e.Key)) return;
            switch (e.Key)
            {
                case Key.F8 when pairing != null: pairing.IsVisible = !pairing.IsVisible; break;
                case Key.E: network?.Pickup(); break;
                case Key.R when network != null: network.Reconnect(); break;
                case Key.Space when network == null && play.Result == null: SetPaused(!paused); break;
                case Key.Escape: Close(); break;
                case Key.R: Restart(); break;
                case Key.F11 when settings.AllowFullscreenSwitch:
                    WindowState = WindowState == WindowState.FullScreen ? WindowState.Normal : WindowState.FullScreen;
                    break;
            }
        };
        KeyUp += (_, e) => keys.Remove(e.Key);
        Deactivated += (_, _) =>
        {
            keys.Clear();
            if (inspection == null && !settings.RunInBackground && verifyDirectory == null && play.Result == null) SetPaused(true);
        };
        Opened += async (_, _) =>
        {
            // Schedule against an absolute deadline: rounding each 60 Hz tick to 16 ms would target 62.5 Hz.
            preciseTimer = timeBeginPeriod(1) == 0;
            clock.Start();
            var periodMs = 1000d / settings.TargetFrameRate;
            var deadline = periodMs;
            while (!closed)
            {
                var waitMs = Math.Max(1, (int)Math.Ceiling(deadline - clock.Elapsed.TotalMilliseconds));
                await Task.Delay(waitMs);
                if (closed) break;
                Tick();
                deadline = Math.Max(clock.Elapsed.TotalMilliseconds, deadline + periodMs);
            }
        };
        Closed += (_, _) =>
        {
            closed = true;
            debugHost?.Dispose();
            if (preciseTimer) timeEndPeriod(1);
            play.Dispose();
            surface.Dispose();
        };
    }

    private static TextBlock Label(int size) => new()
    {
        FontFamily = new FontFamily("Microsoft YaHei UI"),
        FontSize = size,
        Foreground = Brushes.White,
        FontWeight = size >= 16 ? FontWeight.Bold : FontWeight.Normal,
        TextWrapping = TextWrapping.Wrap,
        TextAlignment = TextAlignment.Center
    };

    private static Border Overlay(TextBlock text, VerticalAlignment alignment) => new()
    {
        Child = text,
        Background = Brush.Parse("#EB182236"),
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = alignment,
        Margin = new Thickness(18),
        Padding = new Thickness(19, 11),
        CornerRadius = new CornerRadius(8),
        IsHitTestVisible = false
    };

    private void SetPaused(bool value)
    {
        paused = value;
        inspection?.Log("info", paused ? "模拟已暂停" : "模拟继续");
        lastTick = clock.Elapsed.TotalSeconds;
        accumulator = 0;
        UpdateLabels();
    }

    private void Restart()
    {
        play.Dispose();
        inspection?.Reset();
        play = Playback.Start(project.Module, project.Scene, inspection == null ? null : inspection.ScriptMessage);
        steps = 0;
        SetPaused(false);
        drawnSize = default;
    }

    private void UpdateLabels()
    {
        hud.Text = play.Hud;
        if (network != null)
        {
            hint.Text = network.Hint;
            message.Text = network.ConnectionMessage;
            popup.IsVisible = message.Text != null;
            return;
        }
        var fullscreenHint = settings.AllowFullscreenSwitch ? "     F11 全屏" : "";
        hint.Text = $"{play.Hint}     空格 暂停     R 重开{fullscreenHint}     Esc 退出";
        popup.IsVisible = paused || play.Result != null;
        if (popup.IsVisible) message.Text = play.Result is { } result ? $"{result}    /    R 再来一局" : "已暂停    /    空格继续";
    }

    private Vector2 Input()
    {
        if (verifyDirectory != null && network != null) return network.VerificationInput();
        if (verifyDirectory != null) return steps < 72 ? -Vector2.UnitY : Vector2.UnitY;
        int Down(Key a, Key b) => keys.Contains(a) || keys.Contains(b) ? 1 : 0;
        return new(Down(Key.D, Key.Right) - Down(Key.A, Key.Left), Down(Key.S, Key.Down) - Down(Key.W, Key.Up));
    }

    private void Tick()
    {
        var now = clock.Elapsed.TotalSeconds;
        if (network != null && now >= nextParentCheck)
        {
            nextParentCheck = now + .5;
            if (network.ParentExited) { Close(); return; }
            if (verifyDirectory != null && now > 30 && !network.ReadyToVerify)
                throw new TimeoutException("未收到预期人数的服务器快照。");
        }
        // Let slower test clients capture their screenshots before the first client disconnects.
        if (verificationFinished is double end)
        {
            if (now >= end) Close();
            return;
        }
        var interval = now - lastTick;
        lastTick = now;
        bool active = !paused && play.Result == null;
        if (!active && !surface.GeometryPending && drawnSize == surface.Bounds.Size && verifyDirectory == null) return;
        if (active)
        {
            accumulator += Math.Min(.1, interval);
            while (accumulator >= FixedStep && play.Result == null)
            {
                var input = Input();
                play.Step(input);
                if (input != Vector2.Zero) inputSteps++;
                accumulator -= FixedStep;
                steps++;
            }
        }
        UpdateLabels();
        var start = Stopwatch.GetTimestamp();
        if (!surface.Present(project, play, (float)(steps * FixedStep))) return;
        inspection?.Present(interval);
        drawnSize = surface.Bounds.Size;
        network?.NotifyReady();
        if (network is { ReadyToVerify: false }) return;
        if (verifyDirectory == null) return;
        if (++rendered == 2 && network != null)
            Capture(verifyDirectory, $"network-{network.Options.Index}-start.png");
        if (rendered <= WarmupFrames) return;
        if (rendering.Count < SampleFrames)
        {
            rendering.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            intervals.Add(interval * 1000);
        }
        if (rendering.Count == SampleFrames && (network == null || network.VerificationComplete))
            FinishVerification(verifyDirectory);
    }

    private static object Stats(List<double> samples)
    {
        var ordered = samples.Order().ToArray();
        return new
        {
            meanMs = Math.Round(samples.Average(), 3),
            p95Ms = Math.Round(ordered[(int)Math.Ceiling(samples.Count * .95) - 1], 3)
        };
    }

    private void Capture(string directory, string file)
    {
        Directory.CreateDirectory(directory);
        using var screenshot = new RenderTargetBitmap(new((int)Bounds.Width, (int)Bounds.Height));
        screenshot.Render(this);
        screenshot.Save(Path.Combine(directory, file), new PngBitmapEncoderOptions());
    }

    private void FinishVerification(string directory)
    {
        if (inputSteps == 0) throw new InvalidOperationException("No player input reached the simulation.");
        string? name = network == null ? null : $"network-{network.Options.Index}";
        Capture(directory, name == null ? "game.png" : name + ".png");
        var report = new
        {
            project.Name,
            network = network?.Report(),
            Title,
            fullscreen = WindowState == WindowState.FullScreen,
            showHud = hud.Parent != null,
            showHints = hint.Parent != null,
            CanResize,
            settings.AllowFullscreenSwitch,
            settings.RunInBackground,
            settings.TargetFrameRate,
            settings.MaxRenderHeight,
            surface.Adapter,
            settings.Lighting.RealtimeGI,
            surface.ScreenHistoryLength,
            surface.MotionObjectCount,
            surface.MovingObjectCount,
            settings.Lighting.Reflections,
            settings.Lighting.HardwareRayTracing,
            surface.SupportsRayQuery,
            surface.ReflectionsActive,
            surface.UsingHardwareRayTracing,
            settings.Lighting.VirtualGeometry,
            settings.Lighting.GeometryError,
            settings.Lighting.GeometryPages,
            surface.SupportsVirtualGeometry,
            surface.Geometry,
            surface.SourceTriangles,
            surface.VulkanAllocatedBytes,
            surface.PageUploads,
            surface.PageMisses,
            surface.PageEvictions,
            surface.NearProbeWrites,
            surface.FarProbeWrites,
            target = surface.TargetSize.ToString(),
            samples = rendering.Count,
            warmup = WarmupFrames,
            steps,
            inputSteps,
            meshVulkanAndReadback = Stats(rendering),
            timerInterval = Stats(intervals),
            sampling = "Wall clock on UI thread. Render includes mesh generation, Vulkan draw and bitmap readback. Timer cadence reflects requested scheduling and workload. Neither number measures monitor FPS."
        };
        File.WriteAllText(Path.Combine(directory, name == null ? "performance.json" : name + ".json"),
            JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        if (network == null) Close();
        else verificationFinished = clock.Elapsed.TotalSeconds + 1;
    }
}
