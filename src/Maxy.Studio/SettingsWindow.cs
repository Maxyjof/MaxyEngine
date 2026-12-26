using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Maxy.Runtime;

namespace Maxy.Studio;

sealed partial class Studio
{
    void ShowSettings(bool build = false)
    {
        _ = SettingsWindow(build).ShowDialog(this);
    }

    sealed record SettingTarget(Control Input);

    static Grid SettingRow(string columns, string caption, string explanation, Control input)
    {
        var label = Label(caption, Gray, 12);
        label.Tag = new SettingTarget(input);
        Help(label, caption, explanation);
        Help(input, caption, explanation);
        return Columns(columns, label, input);
    }

    static Grid NumberSetting(string caption, string explanation, TextBox input, string unit, float step, float min, float max, int labelWidth = 134)
    {
        var label = Label(caption, Gray, 12);
        label.Tag = input;
        BindNumberDrag(label, input, step, min, max);
        AutomationProperties.SetName(input, caption);
        var range = FormattableString.Invariant($"{min} – {max}");
        ToolTip.SetTip(input, $"{caption}    {range} {unit}\n{NumericExpression.Hint}");
        var suffix = Label($"{unit}      {range}", "AEAEAE", 12);
        Help(label, caption, $"{explanation}  范围 {range}。", unit);
        Help(input, caption, explanation, unit);
        Help(suffix, caption, explanation, unit);
        var line = Columns($"{labelWidth},94,12,*", label, input, new Border(), suffix);
        line.MinHeight = 24;
        return line;
    }

    // Test the actual label and field pair without saving the draft or moving the user's cursor.
    static async Task VerifySettingNumbers(Window window, int expected)
    {
        var labels = window.GetVisualDescendants().OfType<TextBlock>().Where(l => l.Tag is TextBox).ToArray();
        if (labels.Length != expected) throw new InvalidOperationException("数值标签数量不正确");
        foreach (var caption in window.GetVisualDescendants().OfType<TextBlock>().Where(l => l.Tag is SettingTarget))
            if (!HasHelp(caption) || !HasHelp(((SettingTarget)caption.Tag!).Input))
                throw new InvalidOperationException($"设置项 {caption.Text} 缺少提示");
        using var pointer = new Pointer(54, PointerType.Mouse, true);
        var left = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
        foreach (var label in labels)
        {
            var input = (TextBox)label.Tag!;
            if (!HasHelp(label) || !HasHelp(input)) throw new InvalidOperationException($"数值项 {label.Text} 缺少提示");
            var original = input.Text!;
            var start = label.TranslatePoint(new Point(8, 6), window)!.Value;
            var before = float.Parse(original, CultureInfo.InvariantCulture);
            // Either direction may clamp if this project uses the upper or lower limit.
            foreach (var dx in new[] { 20, -20 })
            {
                var end = start.WithX(start.X + dx);
                label.RaiseEvent(new PointerPressedEventArgs(label, pointer, window, start, 0, left, KeyModifiers.None, 1));
                label.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, label, pointer, window, end, 0, left, KeyModifiers.None));
                label.RaiseEvent(new PointerReleasedEventArgs(label, pointer, window, end, 0, new(), KeyModifiers.None, MouseButton.Left));
                if (float.Parse(input.Text!, CultureInfo.InvariantCulture) != before) break;
            }
            if (float.Parse(input.Text!, CultureInfo.InvariantCulture) == before)
                throw new InvalidOperationException($"拖动 {label.Text} 未更新数值");
            input.Text = original;
        }
        window.Focus();
        await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => { }, Avalonia.Threading.DispatcherPriority.Background);
    }

    async Task VerifySettings(string dir)
    {
        foreach (var (file, build, native) in new[] { ("settings", false, false), ("quality-settings", false, false),
            ("build-settings", true, false), ("native-aot", true, true) })
        {
            var dialog = SettingsWindow(build, verify: build, previewNative: native, quality: file == "quality-settings");
            var closed = dialog.ShowDialog(this);
            try
            {
                await Task.Delay(200);
                await VerifySettingNumbers(dialog, file switch { "settings" => 2, "quality-settings" => 1, _ => 0 });
                using var capture = new RenderTargetBitmap(new PixelSize((int)dialog.Bounds.Width, (int)dialog.Bounds.Height));
                CheckAlignment(dialog, file);
                capture.Render(dialog);
                capture.Save(Path.Combine(dir, file + ".png"), new PngBitmapEncoderOptions());
            }
            finally
            {
                dialog.Close();
                await closed;
            }
        }
    }

    Window SettingsWindow(bool build, bool verify = false, bool previewNative = false, bool quality = false)
    {
        var dialog = new Window
        {
            FontFamily = FontFamily,
            Icon = Icon,
            Width = 850,
            Height = 564,
            MinWidth = 680,
            MinHeight = 400,
            Background = Ink(PanelColor),
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false
        };
        var root = new Grid { RowDefinitions = new("*,Auto") };
        dialog.Content = root;
        var nav = new StackPanel { Spacing = 1 };
        var heading = Label(project.Name, White, 13, true);
        heading.TextTrimming = TextTrimming.CharacterEllipsis;
        ToolTip.SetTip(heading, project.Root);
        var nameBox = Box(Columns("27,*", VectorIcon(Cube, Mint, 17), heading), "303030", 13);
        nav.Children.Add(nameBox);
        var page = new Border();
        var caption = Label("", White, 16, true);
        caption.Margin = new(17, 0);
        var details = new Grid { RowDefinitions = new("46,*") };
        var platform = Label("Windows    /    x64", Mint, 12);
        platform.Margin = new(0, 0, 20, 0);
        Put(details, Columns("*,Auto", caption, platform), 0);
        var scroll = new ScrollViewer { Content = page };
        Put(details, scroll, 0, 1);
        var sidebar = Box(nav, "303030", 0);
        sidebar.BorderBrush = Ink(Dark);
        sidebar.BorderThickness = new(0, 0, 1, 0);
        Put(root, Columns("174,*", sidebar, details), 0);

        static TextBox Field(string hint = "") => new()
        {
            MinWidth = 0,
            MinHeight = 0,
            Height = 24,
            FontSize = 12,
            PlaceholderText = hint,
            Foreground = Ink(White),
            Background = Ink(Inset),
            CornerRadius = new(1),
            VerticalContentAlignment = VerticalAlignment.Center,
            BorderThickness = default,
            Padding = new(6, 0)
        };
        static TextBlock Value(string value)
        {
            var label = Label(value, White, 12);
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            ToolTip.SetTip(label, value);
            return label;
        }
        static Grid Setting(string caption, string explanation, Control input) => SettingRow("150,*", caption, explanation, input);
        static void Section(StackPanel panel, string name, params Grid[] fields)
        {
            var title = Box(Label(name, White, 12, true), "454545", 0);
            title.Padding = new(17, 6);
            title.BorderBrush = Ink(Inset);
            title.BorderThickness = new(0, 1);
            panel.Children.Add(title);
            var content = new StackPanel { Spacing = 5, Margin = new(24, 9, 20, 12) };
            foreach (var line in fields)
            {
                line.MinHeight = 23;
                content.Children.Add(line);
            }
            panel.Children.Add(content);
        }

        static CheckBox ToggleField(string text) => new() { Content = text, MinHeight = 24, FontSize = 12 };
        static ComboBox Options(params string[] labels) => new()
        {
            ItemsSource = labels,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MinHeight = 0, Height = 26, Padding = new(6, 1), Background = Ink(Inset),
            FontSize = 12, CornerRadius = new(1)
        };
        static TextBlock Note(string text) => new()
        {
            Text = text, Foreground = Ink(Gray), FontSize = 12,
            Margin = new(24, 0, 20, 14), TextWrapping = TextWrapping.Wrap
        };
        var title = Field(project.Name);
        var width = Field();
        var height = Field();
        var fullscreen = ToggleField("全屏启动");
        var resizable = ToggleField("允许调整窗口大小");
        var switchFullscreen = ToggleField("允许按 F11 切换全屏");
        var hudEnabled = ToggleField("显示游戏 HUD");
        var showHints = ToggleField("显示底部操作提示");
        var background = ToggleField("失去焦点时继续运行");
        var rate = Field();
        var widthDraft = new DraftNumber(width);
        var heightDraft = new DraftNumber(height);
        var rateDraft = new DraftNumber(rate);
        int[] heights = [540, 720, 900, 1080, 1440, 2160];
        var limits = Options(heights.Select(h => $"{h * 16 / 9} × {h}").ToArray());
        var executable = Field(project.ModuleName);
        var backend = Options("托管  (.NET JIT)", "Microsoft Native AOT  (暂不支持导出)");
        const string backendHelp = "编辑器试玩使用 .NET JIT。Microsoft Native AOT 目前只可保存配置，暂不支持导出。";
        const string nameHelp = "只填写文件名，系统会添加 .exe 后缀。留空时使用游戏模块名。";
        const string previewHelp = "根据当前设置预览启动模式、渲染上限和目标帧率。";
        const string pathHelp = "相对于构建目录的输出路径。实际构建时会填入时间戳。";
        Help(backend, "脚本后端", backendHelp);
        Help(executable, "可执行文件名", nameHelp);
        var projectSlot = new Border();
        var buildSlot = new Border();
        var projectPage = new StackPanel();
        var qualityPage = new StackPanel();
        var buildPage = new StackPanel();
        Section(projectPage, "项目信息",
            Setting("项目目录", "当前项目的根目录，项目设置保存在其中的 ProjectSettings.json。", Value(project.Root)),
            Setting("游戏模块", "加载项目脚本所用的 .NET 程序集。修改脚本后需要重新编译。", Value(project.ModuleName + ".dll")),
            Setting("启动场景", "独立播放器启动时首先加载的场景。", Value(Path.GetFileName(project.ScenePath))));
        Section(projectPage, "独立播放器",
            Setting("脚本后端", backendHelp, projectSlot),
            Setting("窗口标题", "独立播放器标题栏显示的文字，与可执行文件名分开设置。", title),
            NumberSetting("窗口宽度", "独立播放器以窗口模式启动时的宽度。系统显示缩放会影响实际像素数。", width, "逻辑像素", 1, 640, 3840, 150),
            NumberSetting("窗口高度", "独立播放器以窗口模式启动时的高度。系统显示缩放会影响实际像素数。", height, "逻辑像素", 1, 480, 2160, 150),
            Setting("显示模式", "勾选后播放器以全屏启动。窗口宽高用于窗口模式。", fullscreen),
            Setting("窗口缩放", "允许玩家拖动窗口边框调整大小。渲染像素数仍受分辨率上限限制。", resizable),
            Setting("全屏快捷键", "允许玩家按 F11 在窗口和全屏之间切换。", switchFullscreen));
        projectPage.Children.Add(Note("左右拖动宽度或高度标签可调整数值。全屏启动时，此尺寸用于返回窗口模式。"));
        Section(qualityPage, "渲染与刷新",
            Setting("图形接口", "独立播放器使用的渲染接口。运行设备及驱动需支持该版本。", Value("Vulkan 1.3")),
            Setting("渲染分辨率上限", "窗口超过上限时按比例降低内部渲染分辨率。较低的上限能减轻 GPU 负担，但画面可能变模糊。", limits),
            NumberSetting("目标帧率", "独立播放器每秒计划绘制的帧数。降低它可以减轻渲染负担，逻辑仍按 60 Hz 更新。", rate, "FPS", 1, 24, 240, 150),
            Setting("逻辑更新", "每秒执行 60 次固定步长更新，与画面刷新频率分开。", Value("固定 60 Hz")));
        qualityPage.Children.Add(Note("独立播放器保持窗口宽高比，按需降低内部分辨率。实际帧率取决于设备和负载。"));
        Section(qualityPage, "运行行为",
            Setting("后台运行", "切换到其他窗口后仍继续运行游戏，可能增加后台功耗。", background),
            Setting("游戏界面", "控制独立播放器的游戏信息和操作提示。关闭后仍可看到暂停和结果界面。", hudEnabled),
            Setting("操作提示", "在游戏画面底部显示按键说明。需要先启用游戏界面。", showHints));
        qualityPage.Children.Add(Note("关闭后台运行时，切走窗口会暂停游戏，按空格继续。隐藏 HUD 后仍会显示暂停和游戏结果。"));

        var suffix = Label(" .exe", Gray, 12);
        var output = Value("");
        var backendNote = Note("");
        var summary = Value("");
        Section(buildPage, "目标平台",
            Setting("平台", "生成的独立播放器面向此操作系统和处理器架构。", Value("Windows   /   x64")),
            Setting("脚本后端", backendHelp, buildSlot),
            Setting("启动场景", "独立播放器启动时首先加载的场景。", Value(Path.GetFileName(project.ScenePath))),
            Setting("播放器预览", previewHelp, summary));
        Section(buildPage, "输出",
            Setting("可执行文件名", nameHelp, Columns("*,32", executable, suffix)),
            Setting("构建目录", "每次构建在此目录下创建单独的子目录。分发时保留完整子目录。", Value(Path.Combine(Program.Root, "Builds"))),
            Setting("相对路径预览", pathHelp, output));
        buildPage.Children.Add(backendNote);

        var message = Label("", Gray, 12);
        message.TextWrapping = TextWrapping.Wrap;
        message.Margin = new(0, 0, 10, 0);
        var actions = Row(6);
        var reset = Btn("恢复默认值", () => { });
        var cancel = Btn("取消", () => dialog.Close());
        var save = Btn("保存", () => { });
        var export = Btn("保存并构建", () => { }, true);
        foreach (var b in new[] { reset, cancel, save, export })
        {
            b.Focusable = true;
            b.MinWidth = 68;
            b.Height = 27;
            b.Padding = new(11, 0);
            actions.Children.Add(b);
        }
        var footer = Box(Columns("*,Auto", message, actions), "303030", 10);
        footer.BorderBrush = Ink(Dark);
        footer.BorderThickness = new(0, 1, 0, 0);
        Put(root, footer, 0, 1);
        const string screenIcon = "M1 2H17V13H1Z M9 13V16 M5 16H13";
        Button Nav(string text, string icon)
        {
            var button = Btn(text, () => { });
            button.Content = Columns("24,*", VectorIcon(icon, White, 14), Label(text, White, 12));
            button.HorizontalAlignment = button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Padding = new(12, 0);
            button.Focusable = true;
            button.Height = 29;
            button.CornerRadius = new(0);
            nav.Children.Add(button);
            return button;
        }
        var playerTab = Nav("独立播放器", screenIcon);
        var qualityTab = Nav("质量与运行", "M1 4H5 M9 4H17 M5 2H9V6H5Z M1 13H10 M14 13H17 M10 11H14V15H10Z");
        var buildTab = Nav("构建设置", Cube);
        void Navigate(bool showBuild, bool showQuality = false)
        {
            (showBuild ? projectSlot : buildSlot).Child = null;
            (showBuild ? buildSlot : projectSlot).Child = backend;
            page.Child = showBuild ? buildPage : showQuality ? qualityPage : projectPage;
            scroll.Offset = default;
            playerTab.Background = showBuild || showQuality ? Brushes.Transparent : Ink(Blue);
            qualityTab.Background = showQuality ? Ink(Blue) : Brushes.Transparent;
            buildTab.Background = showBuild ? Ink(Blue) : Brushes.Transparent;
            caption.Text = showBuild ? "构建设置" : showQuality ? "项目设置   /   质量与运行" : "项目设置   /   独立播放器";
            dialog.Title = caption.Text + "  —  " + project.Name;
            export.IsVisible = showBuild;
            save.Background = Ink(showBuild ? "555555" : Blue);
        }
        playerTab.Click += (_, _) => Navigate(false);
        qualityTab.Click += (_, _) => Navigate(false, true);
        buildTab.Click += (_, _) => Navigate(true);
        Navigate(build, quality);

        string? loadError = null;
        void Populate(BuildSettings settings)
        {
            widthDraft.Reset(settings.Width);
            heightDraft.Reset(settings.Height);
            title.Text = settings.WindowTitle;
            executable.Text = settings.ExecutableName;
            fullscreen.IsChecked = settings.Fullscreen;
            resizable.IsChecked = settings.Resizable;
            switchFullscreen.IsChecked = settings.AllowFullscreenSwitch;
            hudEnabled.IsChecked = settings.ShowHud;
            showHints.IsChecked = settings.ShowHints;
            background.IsChecked = settings.RunInBackground;
            rateDraft.Reset(settings.TargetFrameRate);
            limits.SelectedIndex = Array.IndexOf(heights, settings.MaxRenderHeight);
            backend.SelectedIndex = settings.Backend == BuildBackend.Managed ? 0 : 1;
        }
        try { Populate(BuildSettings.Load(project.Root)); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            loadError = ex.Message + " 修复文件，或点击“恢复默认值”后保存以替换原配置。";
            Log(loadError, LogLevel.Error);
            Populate(new());
        }

        void Warn(string text)
        {
            message.Foreground = Ink("F5C47C");
            message.Text = text;
            ToolTip.SetTip(message, text);
        }
        bool hasPlayer = File.Exists(Path.Combine(Program.Root, "Player", "Maxy.Player.exe"));
        BuildSettings? Check()
        {
            bool native = backend.SelectedIndex == 1;
            var name = executable.Text ?? "";
            if (name.Length == 0) name = project.ModuleName;
            output.Text = project.ModuleName + "-[时间戳]" + Path.DirectorySeparatorChar + name + ".exe";
            ToolTip.SetTip(output, output.Text);
            Help(output, "相对路径预览", pathHelp);
            backendNote.Foreground = Ink(native ? "F5C47C" : Gray);
            backendNote.Text = native
                ? "Native AOT 需要在编译时注册游戏模块。当前仅验证了内核，尚未接入独立播放器。编辑器试玩仍使用 .NET JIT。"
                : hasPlayer ? "托管构建包含 .NET 运行时和游戏模块。分发时请保留整个构建目录。" : "开发版未附独立播放器。可保存配置并在编辑器中试玩。";
            save.IsEnabled = export.IsEnabled = false;
            showHints.IsEnabled = hudEnabled.IsChecked == true;
            summary.Text = "请检查项目设置";
            ToolTip.SetTip(summary, summary.Text);
            Help(summary, "播放器预览", previewHelp);
            if (loadError != null) { Warn(loadError); return null; }
            if (backend.SelectedIndex < 0) { Warn("请选择脚本后端。"); return null; }
            if (!rateDraft.TryInt(out int fps) || limits.SelectedIndex < 0)
            {
                Warn("请在质量与运行中选择渲染上限并填写整数帧率。");
                return null;
            }
            if (!widthDraft.TryInt(out int w) || !heightDraft.TryInt(out int h))
            {
                Warn("项目设置中的窗口宽度和高度必须是整数。");
                return null;
            }
            var draft = new BuildSettings
            {
                WindowTitle = title.Text ?? "",
                Width = w,
                Height = h,
                Fullscreen = fullscreen.IsChecked == true,
                Resizable = resizable.IsChecked == true,
                AllowFullscreenSwitch = switchFullscreen.IsChecked == true,
                RunInBackground = background.IsChecked == true,
                ShowHints = showHints.IsChecked == true,
                TargetFrameRate = fps,
                MaxRenderHeight = heights[limits.SelectedIndex],
                ShowHud = hudEnabled.IsChecked == true,
                ExecutableName = executable.Text ?? "",
                Backend = native ? BuildBackend.NativeAot : BuildBackend.Managed
            };
            try { draft.Validate(); }
            catch (InvalidDataException ex) { Warn(ex.Message); return null; }
            var mode = draft.Fullscreen ? "全屏" : $"窗口 {w} × {h}";
            summary.Text = $"{mode}   ·   最高 {draft.MaxRenderHeight}p   ·   {fps} FPS";
            ToolTip.SetTip(summary, summary.Text);
            Help(summary, "播放器预览", previewHelp);
            save.IsEnabled = true;
            export.IsEnabled = !native && hasPlayer;
            if (native) Warn("Native AOT 暂仅支持保存。试玩使用 .NET JIT。");
            else
            {
                message.Foreground = Ink(Gray);
                message.Text = "ProjectSettings.json";
                ToolTip.SetTip(message, Path.Combine(project.Root, "ProjectSettings.json"));
            }
            return draft;
        }
        void Apply(bool runExport)
        {
            var draft = Check();
            if (draft == null) return;
            try
            {
                if (runExport) draft.EnsureSupported();
                draft.Save(project.Root);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or InvalidDataException)
            {
                Warn(ex.Message);
                Log(ex.Message, LogLevel.Error, ex.ToString());
                return;
            }
            Log("已保存项目设置   " + project.Name);
            dialog.Close();
            if (runExport) ExportNow();
        }
        foreach (var field in new[] { title, width, height, executable, rate })
            field.TextChanged += (_, _) => Check();
        limits.SelectionChanged += (_, _) => Check();
        fullscreen.IsCheckedChanged += (_, _) => Check();
        hudEnabled.IsCheckedChanged += (_, _) => Check();
        backend.SelectionChanged += (_, _) => Check();
        reset.Click += (_, _) => { loadError = null; Populate(new()); Check(); };
        ToolTip.SetTip(reset, "重置全部项目设置，保存后生效");
        save.Click += (_, _) => Apply(false);
        export.Click += (_, _) => Apply(true);
        dialog.KeyDown += (_, e) =>
        {
            if (e.Key == Key.S && e.KeyModifiers == KeyModifiers.Control)
            {
                e.Handled = true;
                Apply(false);
            }
            if (e.Key == Key.Escape) { e.Handled = true; dialog.Close(); }
        };
        if (verify)
        {
            var original = Check() ?? throw new InvalidDataException(message.Text);
            width.Text = "1920/2";
            height.Text = "sqrt(810000)";
            rate.Text = "360/6";
            if (Check() is not { Width: 960, Height: 900, TargetFrameRate: 60 })
                throw new Exception("Project settings expression failed");
            width.Text = "1921/2";
            if (Check() != null) throw new Exception("Fractional resolution accepted");
            Populate(original);
            width.Text = "639";
            if (Check() != null || save.IsEnabled || export.IsEnabled)
                throw new InvalidOperationException("窗口尺寸校验未生效");
            Populate(original with { ExecutableName = "CON" });
            if (Check() != null || save.IsEnabled) throw new InvalidOperationException("文件名校验未生效");
            Navigate(false, true);
            Populate(original with { TargetFrameRate = 241 });
            if (Check() != null || save.IsEnabled) throw new InvalidOperationException("帧率校验未生效");
            var modified = original with { MaxRenderHeight = 720, TargetFrameRate = 30, ShowHud = false, ShowHints = false,
                RunInBackground = true, AllowFullscreenSwitch = false, Resizable = false };
            Populate(modified);
            Navigate(true);
            if (Check() != modified || showHints.IsEnabled) throw new InvalidOperationException("运行设置回读不一致");
            Navigate(false);
            Populate(original with { Backend = BuildBackend.NativeAot });
            Navigate(true);
            if (Check()?.Backend != BuildBackend.NativeAot || !save.IsEnabled || export.IsEnabled)
                throw new InvalidOperationException("Native AOT 构建限制未生效");
            Populate(original);
            if (Check() != original) throw new InvalidOperationException("设置回读不一致");
            if (previewNative) Populate(original with { Backend = BuildBackend.NativeAot });
        }
        Check();
        return dialog;
    }
}
