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

sealed partial class GameWindow : Window
{
    private const double FixedStep = 1d / 60;
    private const int WarmupFrames = 10;
    private const int SampleFrames = 90;
    private readonly GameProject project;
    private readonly string? verifyDirectory, verifySurface;
    private readonly GameSurface surface;
    private SessionUI sessionUI;
    private SessionUI CreateUI() => new(project.Root, Playback.VisualState(project.Scene, play).Game!);
    private readonly Maxy.Presentation.GameCanvas gameUI = new() { ClipToBounds = true };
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
    private Action<ScriptLog>? ScriptLogSink { get; set; }
    partial void StartInspection(PlayerOptions options);
    partial void AttachInspector(PlayerOptions options, Grid layout);
    partial void InspectKey(Key key);
    partial void ReportFrame(double interval);
    partial void ReportPause(bool value);
    partial void ResetInspection();
#if MAXY_NETWORK
    private readonly NetworkSession? network;
    private double nextParentCheck;
    private double? verificationFinished;
#endif
    private Size drawnSize;

    public GameWindow(GameProject game, PlayerOptions launch)
    {
        project = game;
        gameUI.ProjectRoot = game.Root;
        verifySurface = launch.VerifySurface;
        verifyDirectory = launch.Verify ? launch.VerificationDirectory ?? project.Root : null;
        settings = BuildSettings.Load(game.Root);
        settings.EnsureSupported();
#if MAXY_NETWORK
        var options = launch.Network;
        if (options != null)
            settings = settings with { RunInBackground = true, Fullscreen = false };
#endif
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
        StartInspection(launch);
        if (ScriptLogSink is { } log)
            gameUI.CallbackError = ex => log(new(ScriptLogLevel.Error, ex.GetBaseException().Message, ex.ToString(),
                Guid.Empty, "", "GameUI", "", 0, "Callback"));
#if MAXY_NETWORK
        if (options != null)
        {
            options.Arrange(this);
            Title = $"{Title}    /    {options.Room}    ·    客户端 {options.Index}";
            network = new NetworkSession(game, options);
            play = network;
            hud.FontSize = 14;
            hint.FontSize = 12;
            message.FontSize = 16;
        }
        else
#endif
            play = Playback.Start(game.Module, game.Scene, ScriptLogSink);
        sessionUI = CreateUI();
        popup = Overlay(message, VerticalAlignment.Center);
        popup.IsVisible = false;
        var layout = new Grid { Children = { surface, gameUI, surface.Desk } };
        if (settings.ShowHud) layout.Children.Add(Overlay(hud, VerticalAlignment.Top));
        if (settings.ShowHud && settings.ShowHints) layout.Children.Add(Overlay(hint, VerticalAlignment.Bottom));
        layout.Children.Add(popup);
        AttachInspector(launch, layout);
        Content = layout;
        IPointer? looking = null;
        Point last = default;
        void EndLook()
        {
            if (looking?.Captured == surface) looking.Capture(null);
            looking = null;
        }
        surface.Desk.Connect(surface, () => new Rect(surface.Bounds.Size), () => surface.PresentedCamera,
            () => !paused && play.Result == null, ex => gameUI.CallbackError?.Invoke(ex));
        surface.PointerWheelChanged += (_, e) =>
        {
            if (paused || play.Result != null || e.Delta.Y == 0) return;
            var point = e.GetPosition(surface);
            var uv = new Vector2((float)(point.X / surface.Bounds.Width), (float)(point.Y / surface.Bounds.Height));
            try { e.Handled = surface.Press(uv, Playback.VisualState(project.Scene, play).Game, e.Delta.Y); }
            catch (Exception ex) { gameUI.CallbackError?.Invoke(ex); }
        };
        surface.PointerPressed += (_, e) =>
        {
            if (surface.Desk.Dragging || looking != null) return;
            if (!paused && play.Result == null && surface.PresentedCamera != default &&
                e.GetCurrentPoint(surface).Properties.PointerUpdateKind == PointerUpdateKind.LeftButtonPressed)
            {
                var point = e.GetPosition(surface);
                var uv = new Vector2((float)(point.X / surface.Bounds.Width), (float)(point.Y / surface.Bounds.Height));
                try
                {
                    e.Handled = surface.Press(uv, Playback.VisualState(project.Scene, play).Game);
                    if (e.Handled) surface.Desk.CaptureSlider(e.Pointer, surface);
                }
                catch (Exception ex) { gameUI.CallbackError?.Invoke(ex); }
                return;
            }
            if (paused || !e.GetCurrentPoint(surface).Properties.IsRightButtonPressed ||
                GameCamera.LookTarget(project.Scene, play) == null) return;
            last = e.GetPosition(surface);
            looking = e.Pointer;
            looking.Capture(surface);
            e.Handled = true;
        };
        surface.PointerMoved += (_, e) =>
        {
            if (looking != e.Pointer) return;
            if (paused || !e.GetCurrentPoint(surface).Properties.IsRightButtonPressed ||
                GameCamera.LookTarget(project.Scene, play) is not { } input) { EndLook(); return; }
            var point = e.GetPosition(surface);
            GameCamera.Drag(input, point.X - last.X, point.Y - last.Y);
            last = point;
            e.Handled = true;
        };
        surface.PointerReleased += (_, e) =>
        {
            if (looking == e.Pointer && e.InitialPressMouseButton == MouseButton.Right) EndLook();
        };
        surface.PointerCaptureLost += (_, _) => looking = null;
        KeyDown += (_, e) =>
        {
            if (FocusManager?.GetFocusedElement() is TextBox) { keys.Clear(); return; }
            if (!keys.Add(e.Key)) return;
            InspectKey(e.Key);
            switch (e.Key)
            {
#if MAXY_NETWORK
                case Key.E: network?.Pickup(); break;
                case Key.R when network != null: network.Reconnect(); break;
                case Key.Space when network != null: break;
#endif
                case Key.Space when play.Result == null: SetPaused(!paused); break;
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
            EndLook();
            surface.Desk.EndDrag();
            keys.Clear();
            if (ScriptLogSink == null && !settings.RunInBackground && verifyDirectory == null && play.Result == null) SetPaused(true);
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
        if (value) surface.Desk.EndDrag();
        paused = value;
        ReportPause(paused);
        lastTick = clock.Elapsed.TotalSeconds;
        accumulator = 0;
        UpdateLabels();
    }

    private void Restart()
    {
        surface.Desk.EndDrag();
        play.Dispose();
        ResetInspection();
        play = Playback.Start(project.Module, project.Scene, ScriptLogSink);
        sessionUI = CreateUI();
        steps = 0;
        SetPaused(false);
        drawnSize = default;
    }

    private void UpdateLabels()
    {
        gameUI.Bind(sessionUI.Current);
        gameUI.Refresh();
        if (settings.ShowHud) hud.Text = play.Hud;
#if MAXY_NETWORK
        if (network != null)
        {
            hint.Text = network.Hint;
            message.Text = network.ConnectionMessage;
            popup.IsVisible = message.Text != null;
            return;
        }
#endif
        if (settings.ShowHud && settings.ShowHints)
        {
            var fullscreenHint = settings.AllowFullscreenSwitch ? "     F11 全屏" : "";
            hint.Text = $"{play.Hint}     空格 暂停     R 重开{fullscreenHint}     Esc 退出";
        }
        popup.IsVisible = paused || play.Result != null;
        if (popup.IsVisible) message.Text = play.Result is { } result ? $"{result}    /    R 再来一局" : "已暂停    /    空格继续";
    }

    private Vector2 Input()
    {
#if MAXY_NETWORK
        if (verifyDirectory != null && network != null) return network.VerificationInput();
#endif
        if (verifyDirectory != null) return steps < 72 ? -Vector2.UnitY : Vector2.UnitY;
        if (FocusManager?.GetFocusedElement() is TextBox) return Vector2.Zero;
        int Down(Key a, Key b) => keys.Contains(a) || keys.Contains(b) ? 1 : 0;
        return new(Down(Key.D, Key.Right) - Down(Key.A, Key.Left), Down(Key.S, Key.Down) - Down(Key.W, Key.Up));
    }

    private void Tick()
    {
        var now = clock.Elapsed.TotalSeconds;
#if MAXY_NETWORK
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
#endif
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
        if (!surface.Present(project, play, (float)(steps * FixedStep), gameUI)) return;
        ReportFrame(interval);
        drawnSize = surface.Bounds.Size;
#if MAXY_NETWORK
        network?.NotifyReady();
        if (network is { ReadyToVerify: false }) return;
#endif
        if (verifyDirectory == null) return;
        rendered++;
        if (rendered == WarmupFrames && verifySurface != null)
        {
            var uv = surface.Desk.ProjectCenter(verifySurface, surface.PresentedCamera);
            if (!surface.Press(uv, Playback.VisualState(project.Scene, play).Game))
                throw new InvalidOperationException($"Surface button did not receive input: {verifySurface}");
        }
#if MAXY_NETWORK
        if (rendered == 2 && network != null)
            Capture(verifyDirectory, $"network-{network.Options.Index}-start.png");
#endif
        if (rendered <= WarmupFrames) return;
        if (rendering.Count < SampleFrames)
        {
            rendering.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            intervals.Add(interval * 1000);
        }
#if MAXY_NETWORK
        if (network is { VerificationComplete: false }) return;
#endif
        if (rendering.Count == SampleFrames) FinishVerification(verifyDirectory);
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
        string? name = null;
#if MAXY_NETWORK
        if (network != null) name = $"network-{network.Options.Index}";
#endif
        Capture(directory, name == null ? "game.png" : name + ".png");
        var report = new
        {
            project.Name,
#if MAXY_NETWORK
            network = network?.Report(),
#endif
            Title,
            fullscreen = WindowState == WindowState.FullScreen,
            projectUI = sessionUI.Current != null,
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
            rayTracedShadows = surface.UsingHardwareRayTracing && settings.Lighting is { Shadows: true, RayTracedShadows: true },
            surface.RayInstanceCount,
            surface.RayBlasCount,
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
#if MAXY_NETWORK
        if (network != null)
        {
            verificationFinished = clock.Elapsed.TotalSeconds + 1;
            return;
        }
#endif
        Close();
    }
}
