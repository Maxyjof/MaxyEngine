using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Controls.Primitives;

namespace Maxy.Studio;

sealed partial class Studio
{
    static readonly GameFormat[] formats =
    [
        default, new(16, 9), new(16, 10), new(4, 3), new(3, 2), new(1, 1), new(21, 9), new(9, 16),
        new(960, 540, true), new(1280, 720, true), new(1920, 1080, true), new(2560, 1440, true),
        new(720, 1280, true), new(1080, 1920, true)
    ];
    GameFormat outputFormat;
    double outputZoom;
    bool showPerformance, showGameHud;
    Control sceneStrip = null!, gameStrip = null!;
    Action<Viewport, bool>? syncMainBar, syncDualBar;
    Border? dualBadge;

    Control WithGameTools(Control scene, Grid screen)
    {
        sceneStrip = scene;
        sceneStrip.SizeChanged += (_, e) =>
        {
            sizeSceneToolbar(e.NewSize.Width);
            CloseScenePopup();
        };
        gameStrip = GameToolbar(false, screen);
        gameStrip.IsVisible = false;
        view.BindGameInput(z => { outputZoom = z; SyncGameControls(true); });
        return new Grid { Children = { scene, gameStrip } };
    }

    void ShowGameTools(bool game)
    {
        sceneTab.BorderBrush = game ? Brushes.Transparent : Ink(Mint);
        gameTab.BorderBrush = game ? Ink(Mint) : Brushes.Transparent;
        sceneStrip.IsVisible = !game;
        gameStrip.IsVisible = game;
        SyncGameControls(true);
    }

    void SyncGameControls(bool immediate = false)
    {
        if (view.GameTab)
        {
            overlay.IsVisible = help.IsVisible = showGameHud && view.Game != null;
            overlay.HorizontalAlignment = showPerformance && view.Bounds.Width > 465 ? HorizontalAlignment.Left : HorizontalAlignment.Center;
            overlay.MaxWidth = Math.Max(100, view.Bounds.Width - (showPerformance && view.Bounds.Width > 465 ? 292 : 36));
        }
        syncMainBar?.Invoke(view, immediate);
        if (second != null)
        {
            if (dualBadge != null)
            {
                dualBadge.IsVisible = showGameHud && view.Game != null;
                bool side = showPerformance && second.Bounds.Width > 465;
                dualBadge.HorizontalAlignment = side ? HorizontalAlignment.Left : HorizontalAlignment.Center;
                dualBadge.MaxWidth = Math.Max(100, second.Bounds.Width - (side ? 282 : 28));
                previewHud.TextTrimming = TextTrimming.CharacterEllipsis;
            }
            syncDualBar?.Invoke(second, immediate);
        }
    }

    void SetGameOutput(GameFormat format, double zoom)
    {
        outputFormat = format;
        outputZoom = zoom;
        view.SetOutput(format, zoom);
        second?.SetOutput(format, zoom);
        SyncGameControls(true);
    }

    async void CustomOutput()
    {
        var current = (second ?? view).GameRenderSize;
        var dialog = new Window
        {
            Title = "自定义游戏分辨率", Width = 342, Height = 221,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false, Background = Ink(PanelColor), FontFamily = FontFamily, Icon = Icon
        };
        var body = new StackPanel { Margin = new(18, 12), Spacing = 8 };
        DraftNumber Pixels(string name, int value, int maximum)
        {
            var label = Label(name, Gray, 12);
            var input = new TextBox
            {
                Text = value.ToString(), MinHeight = 0, Height = 26, FontSize = 12,
                Padding = new(6, 2), Background = Ink(Inset), CornerRadius = new(2)
            };
            var draft = new DraftNumber(input);
            draft.Reset(value);
            ToolTip.SetTip(input, NumericExpression.Hint);
            BindNumberDrag(label, input, 1, 64, maximum);
            var unit = Label("  px", Gray, 12);
            var explanation = $"固定游戏视图的渲染{name}，不修改播放器窗口。请输入 64–{maximum} 的整数，长边不能超过短边的 10 倍，总像素不能超过 3840 × 2160。";
            Help(label, name, explanation, "px");
            Help(input, name, explanation, "px");
            Help(unit, name, explanation, "px");
            body.Children.Add(Columns("91,*,30", label, input, unit));
            return draft;
        }
        body.Children.Add(Label("固定渲染像素", White, 13, true));
        var width = Pixels("宽度", Math.Clamp(current.Width, 64, 3840), 3840);
        var height = Pixels("高度", Math.Clamp(current.Height, 64, 3840), 3840);
        var note = Label("每边 64–3840 px，最多 829 万像素。", Gray, 12);
        body.Children.Add(note);
        void Apply()
        {
            if (!width.TryInt(out int x) || !height.TryInt(out int y) ||
                x is < 64 or > 3840 || y is < 64 or > 3840 || x * y > 3840 * 2160 || x > 10 * y || y > 10 * x)
            {
                note.Text = "尺寸须为 64–3840 整数，长宽比 ≤ 10，最多 829 万像素。";
                note.Foreground = Ink("FFC573");
                return;
            }
            SetGameOutput(new(x, y, true), 0);
            dialog.Close();
        }
        var buttons = Row(6);
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        buttons.Children.Add(Btn("取消", dialog.Close));
        buttons.Children.Add(Btn("应用并适配", Apply, true));
        body.Children.Add(buttons);
        dialog.Content = body;
        dialog.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) Apply();
            else if (e.Key == Key.Escape) dialog.Close();
        };
        await dialog.ShowDialog(this);
    }

    void FormatMenu(Button anchor)
    {
        var menu = new ContextMenu();
        bool fixedSize = false;
        foreach (var format in formats)
        {
            if (format.Fixed != fixedSize) { menu.Items.Add(new Separator()); fixedSize = true; }
            var item = new MenuItem { Header = (format == outputFormat ? "✓  " : "     ") + format.Title + (format.Fixed ? "  px" : "") };
            item.Click += (_, _) => SetGameOutput(format, 0);
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        var custom = new MenuItem { Header = "自定义分辨率…" };
        custom.Click += (_, _) => CustomOutput();
        menu.Items.Add(custom);
        menu.Open(anchor);
    }

    Control GameToolbar(bool dual, Grid screen)
    {
        var left = Row(3);
        var right = Row(3);
        right.HorizontalAlignment = HorizontalAlignment.Right;
        Button Small(StackPanel destination, string title, string tip, Action run)
        {
            var button = Btn(title, run);
            button.Padding = new(6, 0);
            button.Height = 20;
            button.VerticalAlignment = VerticalAlignment.Center;
            button.MinHeight = 0;
            button.Background = Ink("494949");
            Describe(button, tip);
            destination.Children.Add(button);
            return button;
        }
        var label = Caption(GameIcon, "游戏", White, 13);
        label.Margin = new Thickness(3, 0, 6, 0);
        if (dual)
        {
            FocusHeader(label, new(3, true));
            left.Children.Add(label);
        }
        var format = Small(left, "", "游戏宽高比或固定渲染像素", () => { });
        Help(format, "游戏分辨率", "选择比例时，渲染尺寸随视图变化。选择固定像素可在不同窗口大小下检查同一分辨率。");
        format.Click += (_, _) => FormatMenu(format);
        var resolution = Label("", "C4C9CE", 11);
        resolution.Margin = new(4, 0);
        Help(resolution, "当前渲染尺寸", "按比例预览时显示实际像素，固定分辨率时显示实际宽高比。");
        left.Children.Add(resolution);
        bool changing = false;
        var scale = new Slider { Minimum = Math.Log(.05), Maximum = Math.Log(10), Width = 284, Height = 40 };
        var track = new Viewbox { Width = 142, Height = 20, Child = scale, VerticalAlignment = VerticalAlignment.Center };
        scale.ValueChanged += (_, _) => { if (!changing) SetGameOutput(outputFormat, Math.Exp(scale.Value)); };
        scale.Focusable = false;
        Help(scale, "画面缩放", "仅改变预览大小，保留渲染分辨率。滚轮缩放，中键拖动画面。");
        left.Children.Add(track);
        var zoom = Small(left, "", "实际像素倍率 · 滚轮缩放，中键拖动", () => { });
        Help(zoom, "预览倍率", "选择 1× 检查原始像素，或选适配窗口查看完整画面。");
        zoom.Click += (_, _) =>
        {
            var menu = new ContextMenu();
            foreach (var multiplier in new[] { 0d, .25, .5, .75, 1, 1.5, 2, 4, 8, 10 })
            {
                var item = new MenuItem { Header = multiplier == 0 ? "适配窗口" : multiplier + "×" };
                item.Click += (_, _) => SetGameOutput(outputFormat, multiplier);
                menu.Items.Add(item);
            }
            menu.Open(zoom);
        };
        var fit = Small(left, "适配", "适配窗口并居中", () => SetGameOutput(outputFormat, 0));
        var hudToggle = Small(right, "诊断", "显示或隐藏开发诊断文字", () => { showGameHud = !showGameHud; SyncGameControls(true); });
        var statsToggle = Small(right, "统计", "显示或隐藏此视图的性能统计", () => { showPerformance = !showPerformance; SyncGameControls(true); });

        var heading = Label("游戏视图统计", White, 12, true);
        var profilerButton = Small(right, "分析", "打开性能分析器，查看历史采样与 GPU 时间", ShowProfiler);
        Help(fit, "适配窗口", "恢复自动缩放，保持宽高比并显示完整画面。");
        Help(hudToggle, "开发诊断", "显示项目报告的运行状态和按键提示。项目自定义 UI 独立显示。");
        Help(statsToggle, "性能统计", "查看渲染耗时、几何数量和托管内存。托管堆和垃圾回收次数统计整个编辑器进程。");
        Help(profilerButton, "性能分析器", "对照连续多帧的耗时，定位偶发卡顿。GPU 数据取决于设备支持。");
        var rate = Label("", "A4D9FB", 12, true);
        rate.HorizontalAlignment = HorizontalAlignment.Right;
        var keys = Label("", "B4BFCE", 12);
        var values = Label("", "F0F3F8", 12);
        keys.LineHeight = values.LineHeight = 19;
        values.TextAlignment = TextAlignment.Right;
        values.TextTrimming = TextTrimming.CharacterEllipsis;
        var adapter = Label("", "AFC6DC", 11);
        adapter.TextTrimming = TextTrimming.CharacterEllipsis;
        var perf = Box(new StackPanel { Spacing = 4, Children = {
            Columns("*,Auto", heading, rate),
            new Border { Background = Ink("49525E"), Height = 1 },
            Columns("78,*", keys, values), adapter
        } }, "EF22272E", 10, 3);
        perf.BorderBrush = Ink("50555D"); perf.BorderThickness = new(1);
        perf.HorizontalAlignment = HorizontalAlignment.Right;
        perf.VerticalAlignment = VerticalAlignment.Top;
        perf.Margin = new(8);
        perf.IsVisible = false;
        perf.IsHitTestVisible = false;
        screen.Children.Add(perf);
        var strip = Box(Columns("*,Auto", left, right), "393939", 0);
        strip.Padding = new(5, 0);
        strip.ClipToBounds = true;
        var fullGraph = Caption(GraphIcon, "分析", White, 13);
        var smallGraph = Caption(GraphIcon, "", White, 13);
        strip.SizeChanged += (_, e) =>
        {
            double w = e.NewSize.Width;
            label.IsVisible = w >= 430;
            resolution.IsVisible = w >= 530;
            track.IsVisible = w >= 610;
            profilerButton.Content = w >= 385 ? fullGraph : smallGraph;
            track.Width = Math.Clamp(w - 530, 80, 162);
            scale.Width = 2 * track.Width;
            // "适配" is also available as the first zoom preset.
            fit.IsVisible = w >= 385;
            hudToggle.IsVisible = w >= 280;
            zoom.IsVisible = w >= 245;
        };

        long previous = 0;
        double sampleTime = -1;
        string fps = "—";
        void Update(Viewport camera, bool immediate)
        {
            bool visible = dual || view.GameTab;
            perf.IsVisible = visible && showPerformance;
            if (!visible) return;
            var now = clock.Elapsed.TotalSeconds;
            if (!immediate && now - sampleTime < .32) return;
            if (now - sampleTime >= .32)
            {
                if (sampleTime >= 0 && camera.RenderedFrames >= previous)
                    fps = ((camera.RenderedFrames - previous) / (now - sampleTime)).ToString("F1");
                sampleTime = now;
                previous = camera.RenderedFrames;
            }
            changing = true;
            scale.Value = Math.Clamp(Math.Log(Math.Max(.05, camera.GameScale)), scale.Minimum, scale.Maximum);
            changing = false;
            zoom.Content = $"{camera.GameScale:0.00}× ▾";
            fit.Background = Ink(outputZoom == 0 ? Blue : "494949");
            statsToggle.Background = Ink(showPerformance ? Blue : "494949");
            hudToggle.Background = Ink(showGameHud ? Blue : "494949");
            format.Content = outputFormat.Title + "   ▾";
            var size = camera.GameRenderSize;
            int x = size.Width, y = size.Height;
            while (y != 0) (x, y) = (y, x % y);
            resolution.Text = outputFormat.Fixed
                ? $"{size.Width / x} : {size.Height / x}"
                : $"{size.Width} × {size.Height}";
            if (!showPerformance) return;
            var state = camera.Game == null ? "预览" : paused ? "暂停" : camera.Game.Result != null ? "结束" : fps + " FPS";
            var geometry = camera.Geometry;
            var details = new List<(string Name, string Value)>
            {
                ("渲染目标", $"{size.Width} × {size.Height} px"),
                ("视图总耗时", $"{camera.FrameMilliseconds:F2} ms"),
                ("GPU 绘制", camera.GpuMilliseconds is double gpu ? $"{gpu:F2} ms" : "不可用"),
                ("提交三角形", $"{camera.SubmittedTriangles:N0}")
            };
            if (geometry.Active)
            {
                details.Add(("可见簇 / 总簇", $"{geometry.Visible:N0} / {geometry.Meshlets:N0}"));
                details.Add(("驻留页 / 预算", $"{geometry.ResidentPages:N0} / {camera.Lighting.GeometryPages:N0}"));
                details.Add(("驻留容量", $"{geometry.ResidentBytes / 1048576d:F2} MiB"));
                details.Add(("缺页 / 回退", $"{geometry.Misses:N0} / {geometry.Fallbacks:N0}"));
                details.Add(("上传 / 淘汰", $"{geometry.Uploads:N0} / {geometry.Evictions:N0}"));
                details.Add(("间接绘制", $"{geometry.DrawCalls:N0} 次"));
                details.Add(("原始三角形", $"{camera.TriangleCount:N0}"));
            }
            else if (camera.Lighting.VirtualGeometry) details.Add(("虚拟几何", "常规绘制"));
            if (camera.UsingHardwareRayTracing)
                details.Add(("光追实例 / BLAS", $"{camera.RayInstanceCount:N0} / {camera.RayBlasCount:N0}"));
            details.AddRange([
                ("实时反射", !camera.ReflectionsActive ? "关闭" : camera.UsingHardwareRayTracing ? "硬件光追" : "软件追踪"),
                ("太阳阴影", !camera.Lighting.Shadows ? "关闭" : camera.UsingHardwareRayTracing && camera.Lighting.RayTracedShadows ? "光追软阴影" : "过滤阴影贴图"),
                ("提交顶点", $"{camera.SubmittedTriangles * 3L:N0}"),
                ("场景对象", $"{camera.Scene.Items.Length:N0}"),
                ("逻辑时间", $"{(camera.Game == null ? 0 : camera.Time):F2} s"),
                ("托管堆", $"{GC.GetTotalMemory(false) / 1048576d:F1} MiB"),
                ("GC 次数", $"{GC.CollectionCount(0)} / {GC.CollectionCount(1)} / {GC.CollectionCount(2)}")
            ]);
            bool stackHud = showGameHud && (dual || camera.Game != null) && camera.Bounds.Width <= 465;
            perf.Margin = new Thickness(8, stackHud ? dual ? 36 : 52 : 8, 8, 8);
            int capacity = (int)((camera.Bounds.Height - perf.Margin.Top - 60) / 19);
            int count = Math.Clamp(capacity, 0, details.Count);
            rate.Text = state;
            keys.Text = string.Join('\n', details.Take(count).Select(row => row.Name));
            values.Text = string.Join('\n', details.Take(count).Select(row => row.Value));
            adapter.IsVisible = capacity > details.Count;
            adapter.Text = camera.Adapter;
            perf.Width = Math.Clamp(camera.Bounds.Width - 16, 0, 242);
            perf.IsVisible = perf.Width >= 188 && capacity >= 0;
        }
        if (dual) syncDualBar = Update;
        else syncMainBar = Update;
        return strip;
    }

    async Task VerifyGameTools(Action<string> screenshot)
    {
        if (dock.Dual) { await VerifyDualGameTools(screenshot); return; }
        bool previous = view.GameTab;
        Tab(true);
        try { await CheckGameOutput(view, screenshot, "game-stats"); }
        finally { Tab(previous); }
    }

    async Task VerifyDualGameTools(Action<string> screenshot)
    {
        if (second == null) throw new InvalidOperationException("缺少双视图游戏面板");
        await CheckGameOutput(second, screenshot, "game-stats-dual");
    }

    async Task CheckGameOutput(Viewport camera, Action<string> screenshot, string name)
    {
        var old = (outputFormat, outputZoom, showPerformance, showGameHud);
        try
        {
            showPerformance = true;
            showGameHud = false;
            SetGameOutput(new(1280, 720, true), 0);
            await Task.Delay(420);
            screenshot(name);
            if (camera.PixelWidth != 1280 || camera.PixelHeight != 720) throw new Exception("Fixed resolution failed");
            SetGameOutput(outputFormat, 1.5);
            await Task.Delay(95);
            if (camera.PixelWidth != 1280 || camera.PixelHeight != 720 || camera.GameScale != 1.5)
                throw new Exception("Game magnification changed render resolution");
            SetGameOutput(new(4, 3), 0);
            await Task.Delay(120);
            if (camera.PixelWidth * 3 != camera.PixelHeight * 4) throw new Exception("Game aspect ratio failed");
        }
        finally
        {
            (outputFormat, outputZoom, showPerformance, showGameHud) = old;
            SetGameOutput(outputFormat, outputZoom);
        }
    }
}
