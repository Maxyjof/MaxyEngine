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
using Maxy.Rendering;

namespace Maxy.Studio;

sealed partial class Studio
{
    void ShowSettings(bool build = false)
    {
        _ = SettingsWindow(build).ShowDialog(this);
    }

    sealed record SettingTarget(Control Input);

    static void InstallNetworkExample(string template, string target)
    {
        if (!File.Exists(template)) throw new FileNotFoundException("缺少联机示例模板，请重新构建编辑器。");
        File.Copy(template, target, overwrite: false);
    }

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
        foreach (var (file, build, native) in new[] { ("settings", false, false), ("quality-settings", false, false), ("lighting-settings", false, false),
            ("build-settings", true, false), ("native-aot", true, true) })
        {
            var before = view.Lighting;
            var dialog = SettingsWindow(build, verify: build, previewNative: native, quality: file == "quality-settings", lighting: file == "lighting-settings");
            var closed = dialog.ShowDialog(this);
            try
            {
                await Task.Delay(200);
                await VerifySettingNumbers(dialog, file switch { "settings" => 2, "quality-settings" => 3, "lighting-settings" => 8, _ => 0 });
                if (file == "quality-settings")
                {
                    if (!view.Lighting.VirtualGeometry) throw new Exception("虚拟几何预览未开启");
                    var temp = Directory.CreateDirectory(Path.Combine(dir, "GeometryRoundtrip")).FullName;
                    var draft = new BuildSettings { Lighting = view.Lighting };
                    draft.Save(temp);
                    if (BuildSettings.Load(temp) != draft) throw new Exception("虚拟几何设置磁盘回读不一致");
                }
                if (file == "lighting-settings")
                {
                    if (view.Lighting is not { RealtimeGI: true, ScreenGI: true, Denoise: true, Reflections: true, HardwareRayTracing: true, RayTracedShadows: true })
                        throw new Exception("环境光照页未开启屏幕追踪、降噪与实时反射预览");
                    var temp = Directory.CreateDirectory(Path.Combine(dir, "LightingRoundtrip")).FullName;
                    var draft = new BuildSettings { Lighting = view.Lighting };
                    draft.Save(temp);
                    if (BuildSettings.Load(temp) != draft) throw new Exception("环境光照磁盘回读不一致");
                }
                using var capture = new RenderTargetBitmap(new PixelSize((int)dialog.Bounds.Width, (int)dialog.Bounds.Height));
                CheckAlignment(dialog, file);
                capture.Render(dialog);
                capture.Save(Path.Combine(dir, file + ".png"), new PngBitmapEncoderOptions());
            }
            finally
            {
                dialog.Close();
                await closed;
                if (view.Lighting != before) throw new Exception("取消项目设置未还原光照");
            }
        }
    }

    Window SettingsWindow(bool build, bool verify = false, bool previewNative = false, bool quality = false, bool lighting = false)
    {
        var dialog = new Window
        {
            FontFamily = FontFamily,
            Icon = Icon,
            Width = 850,
            Height = 666,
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
        var hudEnabled = ToggleField("显示开发诊断文字");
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
        var virtualGeometry = ToggleField("启用虚拟几何");
        var errorPixels = Field();
        var pageBudget = Field();
        var errorDraft = new DraftNumber(errorPixels, false);
        var pagesDraft = new DraftNumber(pageBudget);
        const string geometryHelp = "将三角形分簇，交给 GPU 判断可见性并间接绘制。细节按需加载，阴影和间接光仍使用完整场景。";
        Help(virtualGeometry, "虚拟几何", geometryHelp);
        var geometryPath = Value(view.SupportsVirtualGeometry ? "本机支持 GPU 间接绘制" : "本机将使用常规绘制");
        Help(geometryPath, "本机几何能力", "独立播放器会在启动时重新判断设备能力。");
        var errorRow = NumberSetting("屏幕误差", "简化几何在画面中允许的投影误差。越小越精细，通常需要更多细节页。", errorPixels, "像素", .1f, 0, 32, 150);
        var pagesRow = NumberSetting("细节页预算", "同时驻留的高精度几何页数上限。超出预算或等待加载时使用常驻的粗略几何。", pageBudget, "页", 1, 1, 8192, 150);
        Section(qualityPage, "虚拟几何",
            Setting("绘制方式", geometryHelp, Columns("138,*", virtualGeometry, geometryPath)),
            errorRow, pagesRow);
        qualityPage.Children.Add(Note("在游戏视图打开「统计」，可查看提交的三角形数量、可见簇与驻留页。"));
        Section(qualityPage, "运行行为",
            Setting("后台运行", "切换到其他窗口后仍继续运行游戏，可能增加后台功耗。", background),
            Setting("开发诊断", "仅在独立播放器中叠加项目报告的状态，默认关闭。游戏自己创建的 UI 不受影响。", hudEnabled),
            Setting("操作提示", "在游戏画面底部显示按键说明。需要先启用开发诊断。", showHints));
        qualityPage.Children.Add(Note("关闭后台运行时，切走窗口会暂停游戏，按空格继续。隐藏诊断后仍会显示暂停和游戏结果。"));

        var lightingPage = new StackPanel();
        var giMode = Options("轻量    /    关闭实时 GI", "高画质    /    开启实时 GI");
        var screenGI = ToggleField("启用追踪");
        var denoise = ToggleField("时空降噪");
        var screenStrength = Field();
        var screenDraft = new DraftNumber(screenStrength, false);
        const string screenHelp = "开启实时 GI 后，可利用画面内的深度和颜色补充近处反弹光。画面外的物体仍由世界空间探针处理。";
        Help(screenGI, "屏幕空间 GI", screenHelp);
        Help(denoise, "时空降噪", "结合相邻像素与前几帧的采样，减少间接光中的噪点和闪烁。关闭可查看原始追踪结果。");
        var screenRow = Setting("屏幕空间 GI", screenHelp, Columns("118,*", screenGI, denoise));
        var strengthRow = NumberSetting("屏幕反弹强度", "只调整屏幕追踪补充的反弹光。设为 0 时仍保留世界空间探针的光照。", screenStrength, "倍", .01f, 0, 3, 150);
        var reflections = ToggleField("启用反射");
        var hardware = ToggleField("优先硬件光追");
        var rayPath = Value("");
        const string reflectionHelp = "在光滑表面追踪场景中物体的反射，包含画面外的物体。可独立于实时 GI 开启，会增加绘制开销。";
        const string hardwareHelp = "优先使用 Vulkan Ray Query。设备不支持时自动改用软件追踪。关闭此选项可强制使用软件追踪。";
        Help(reflections, "实时反射", reflectionHelp);
        Help(hardware, "优先硬件光追", hardwareHelp);
        Help(rayPath, "本机反射方式", "显示当前设置在本机上选择的反射方式。独立播放器会根据运行设备重新判断。");
        var sky = ToggleField("显示天空");
        var skyPreset = Options("晴空", "暖霞", "阴天");
        var shadows = ToggleField("投射实时阴影");
        var softShadows = ToggleField("光追软阴影");
        Help(softShadows, "光追软阴影", "开启硬件光追和实时阴影后，对太阳圆盘多次采样。无 Ray Query 支持时使用过滤阴影贴图。");
        var elevation = Field();
        var azimuth = Field();
        var sun = Field();
        var ambient = Field();
        var bounce = Field();
        var fog = Field();
        var exposure = Field();
        var elevationDraft = new DraftNumber(elevation, false);
        var azimuthDraft = new DraftNumber(azimuth, false);
        var sunDraft = new DraftNumber(sun, false);
        var ambientDraft = new DraftNumber(ambient, false);
        var bounceDraft = new DraftNumber(bounce, false);
        var fogDraft = new DraftNumber(fog, false);
        var exposureDraft = new DraftNumber(exposure, false);
        var bounceRow = NumberSetting("探针反弹强度", "调节世界空间探针估算的漫反射光。只在实时 GI 开启时生效。", bounce, "倍", .01f, 0, 3, 150);
        Section(lightingPage, "全局光照与环境",
            Setting("全局光照 (GI)", "高画质会实时估算间接光，无需手动烘焙。轻量模式保留直接光、环境光和可选阴影。切换模式保留各项参数。", giMode),
            bounceRow,
            screenRow,
            strengthRow,
            Setting("实时反射", reflectionHelp, Columns("118,130,*", reflections, hardware, rayPath)),
            Setting("天空背景", "控制是否绘制天空背景。关闭后仍可单独调整太阳与环境光。", sky),
            Setting("天空预设", "选择晴空、暖霞或阴天的环境色调。太阳的位置由下方两个角度控制。", skyPreset),
            NumberSetting("环境光强度", "调节基础环境亮度。阴影过暗时可适当提高，过高会削弱明暗对比。", ambient, "倍", .01f, 0, 2, 150),
            NumberSetting("雾强度", "让远处的物体逐渐融入天空色。设为 0 可关闭雾。", fog, "倍", .01f, 0, 3, 150),
            NumberSetting("曝光", "调整画面整体亮度。数值越高，亮部越容易失去细节。", exposure, "倍", .01f, .1f, 3, 150));
        Section(lightingPage, "太阳与阴影",
            NumberSetting("太阳高度角", "太阳相对地平线的角度。降低高度角可以拉长地面上的影子。", elevation, "°", .25f, 5, 89, 150),
            NumberSetting("太阳方位角", "太阳相对世界坐标的水平方向。0° 位于 +Z，90° 位于 +X，360° 回到 +Z。", azimuth, "°", .5f, 0, 360, 150),
            NumberSetting("阳光强度", "调节太阳直射光。设为 0 时不再有直射光，环境光仍可保留。", sun, "倍", .01f, 0, 4, 150),
            Setting("实时阴影", "让物体遮挡太阳直射光。可在轻量和高画质模式下独立切换。", Columns("145,*", shadows, softShadows)));
        lightingPage.Children.Add(Note(view.SupportsRealtimeGI
            ? "实时 GI 随视图焦点移动，近场宽 32 米，远场宽 128 米。取消会恢复原值。"
            : "当前 Vulkan 队列不支持计算着色器，实时 GI 将回退到轻量光照。"));

        var packageDraft = new PackageSettings();
        var packageSummary = Value("");
        var manage = Btn("包管理器…", () => { });
        manage.Focusable = true;
        Help(manage, "包管理器", "按功能选择构建内容，查看组件依赖和运行时资源。");
        var suffix = Label(" .exe", Gray, 12);
        var output = Value("");
        var backendNote = Note("");
        var summary = Value("");
        Section(buildPage, "目标平台",
            Setting("平台", "生成的独立播放器面向此操作系统和处理器架构。", Value("Windows   /   x64")),
            Setting("脚本后端", backendHelp, buildSlot),
            Setting("启动场景", "独立播放器启动时首先加载的场景。", Value(Path.GetFileName(project.ScenePath))),
            Setting("播放器预览", previewHelp, summary),
            Setting("功能包", "查看独立播放器会包含哪些功能。点击管理功能包可以调整依赖。", Columns("*,Auto", packageSummary, manage)));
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
        var lightTab = Nav("环境与光照", "M9 5A4 4 0 1 0 9 13A4 4 0 1 0 9 5 M9 0V3 M9 15V18 M0 9H3 M15 9H18 M2 2L4.5 4.5 M13.5 13.5L16 16 M2 16L4.5 13.5 M13.5 4.5L16 2");
        var packagesTab = Nav("包管理器…", "M1 1H7V7H1Z M11 1H17V7H11Z M1 11H7V17H1Z M11 14H17 M14 11V17");
        var buildTab = Nav("构建设置", Cube);
        void Navigate(bool showBuild, bool showQuality = false, bool showLighting = false)
        {
            (showBuild ? projectSlot : buildSlot).Child = null;
            (showBuild ? buildSlot : projectSlot).Child = backend;
            page.Child = showBuild ? buildPage : showQuality ? qualityPage : showLighting ? lightingPage : projectPage;
            scroll.Offset = default;
            playerTab.Background = showBuild || showQuality || showLighting ? Brushes.Transparent : Ink(Blue);
            qualityTab.Background = showQuality ? Ink(Blue) : Brushes.Transparent;
            lightTab.Background = showLighting ? Ink(Blue) : Brushes.Transparent;
            packagesTab.Background = Brushes.Transparent;
            buildTab.Background = showBuild ? Ink(Blue) : Brushes.Transparent;
            caption.Text = showBuild ? "构建设置" : showQuality ? "项目设置   /   质量与运行" : showLighting ? "项目设置   /   环境与光照" : "项目设置   /   独立播放器";
            dialog.Title = caption.Text + "  —  " + project.Name;
            export.IsVisible = showBuild;
            save.Background = Ink(showBuild ? "555555" : Blue);
        }
        playerTab.Click += (_, _) => Navigate(false);
        qualityTab.Click += (_, _) => Navigate(false, true);
        buildTab.Click += (_, _) => Navigate(true);
        lightTab.Click += (_, _) => Navigate(false, showLighting: true);
        Navigate(build, quality, lighting);

        string? loadError = null;
        void Populate(BuildSettings settings)
        {
            packageDraft = settings.Packages;
            var light = settings.Lighting;
            virtualGeometry.IsChecked = light.VirtualGeometry;
            errorDraft.Reset(light.GeometryError);
            pagesDraft.Reset(light.GeometryPages);
            giMode.SelectedIndex = light.RealtimeGI ? 1 : 0;
            screenGI.IsChecked = light.ScreenGI;
            denoise.IsChecked = light.Denoise;
            screenDraft.Reset(light.ScreenStrength);
            reflections.IsChecked = light.Reflections;
            hardware.IsChecked = light.HardwareRayTracing;
            sky.IsChecked = light.Sky;
            skyPreset.SelectedIndex = light.SkyPreset;
            shadows.IsChecked = light.Shadows;
            softShadows.IsChecked = light.RayTracedShadows;
            elevationDraft.Reset(light.SunElevation);
            azimuthDraft.Reset(light.SunAzimuth);
            sunDraft.Reset(light.SunIntensity);
            ambientDraft.Reset(light.Ambient);
            bounceDraft.Reset(light.Bounce);
            fogDraft.Reset(light.Fog);
            exposureDraft.Reset(light.Exposure);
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
        PackageSettings? resolvedSettings = null;
        string? packageError = null;
        bool hasPlayer = false;
        void ShowPackages(PackageSettings settings)
        {
            if (resolvedSettings == settings) return;
            static void Display(TextBlock label, string text, string color)
            {
                label.Text = text;
                label.Foreground = Ink(color);
                if (!HasHelp(label)) ToolTip.SetTip(label, text);
            }

            resolvedSettings = settings;
            packageError = null;
            hasPlayer = false;
            try
            {
                var plan = PackagePlan.Resolve(project, EditableScene, settings, view.Lighting);
                var host = Path.Combine(Program.Root, "Players", plan.Variant, "Maxy.Player.exe");
                hasPlayer = File.Exists(host);
                Display(packageSummary, $"{plan.Variant}   ·   {Catalogue.Count(i => Included(i,plan))} 个包", White);
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or BadImageFormatException or System.Text.Json.JsonException)
            {
                packageError = ex.Message;
                hasPlayer = false;
                Display(packageSummary, "请检查功能包依赖", "F5C47C");
            }
        }
        var initialLight = view.Lighting;
        bool finished = false;
        dialog.Closed += (_, _) =>
        {
            finished = true;
            if (view.Lighting != initialLight) ApplyLighting(initialLight);
        };
        BuildSettings? Check()
        {
            bool native = backend.SelectedIndex == 1;
            ShowPackages(packageDraft);
            var name = executable.Text ?? "";
            if (name.Length == 0) name = project.ModuleName;
            output.Text = project.ModuleName + "-[时间戳]" + Path.DirectorySeparatorChar + name + ".exe";
            ToolTip.SetTip(output, output.Text);
            Help(output, "相对路径预览", pathHelp);
            backendNote.Foreground = Ink(native || !hasPlayer ? "F5C47C" : Gray);
            backendNote.Text = native
                ? "Native AOT 需要在编译时注册游戏模块。当前仅验证了内核，尚未接入独立播放器。编辑器试玩仍使用 .NET JIT。"
                : packageError ?? (hasPlayer ? "分发时请保留整个构建目录。可选功能取决于上方的功能包配置。" : "缺少对应播放器，请生成发布包。");
            save.IsEnabled = export.IsEnabled = false;
            showHints.IsEnabled = hudEnabled.IsChecked == true;
            // Keep invalid drafts editable even after switching off their effect.
            bool geometry = virtualGeometry.IsChecked == true;
            bool validError = errorDraft.TryFloat(out float pixels) && pixels is >= 0 and <= 32;
            bool validPages = pagesDraft.TryInt(out int pages) && pages is >= 1 and <= 8192;
            errorRow.IsEnabled = geometry || !validError;
            pagesRow.IsEnabled = geometry || !validPages;
            bool realtime = giMode.SelectedIndex == 1;
            bool trace = realtime && screenGI.IsChecked == true;
            screenRow.IsEnabled = realtime;
            denoise.IsEnabled = trace;
            hardware.IsEnabled = reflections.IsChecked == true;
            softShadows.IsEnabled = hardware.IsEnabled && hardware.IsChecked == true && shadows.IsChecked == true;
            rayPath.Text = !hardware.IsEnabled ? "" : hardware.IsChecked != true ? "本机软件追踪"
                : view.SupportsRayQuery ? "本机硬件光追" : "本机回退到软件追踪";
            bool validBounce = bounceDraft.TryFloat(out float indirect);
            bool validScreen = screenDraft.TryFloat(out float gain);
            bounceRow.IsEnabled = realtime || !validBounce || indirect is < 0 or > 3;
            strengthRow.IsEnabled = trace || !validScreen || gain is < 0 or > 3;
            summary.Text = "请检查项目设置";
            ToolTip.SetTip(summary, summary.Text);
            Help(summary, "播放器预览", previewHelp);
            if (loadError != null) { Warn(loadError); return null; }
            if (backend.SelectedIndex < 0) { Warn("请选择脚本后端。"); return null; }
            if (!validError || !validPages)
            {
                Warn("请在质量与运行中填写 0 至 32 像素的误差和 1 至 8192 的整数页数。");
                return null;
            }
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
            if (!elevationDraft.TryFloat(out float sunHeight) || !azimuthDraft.TryFloat(out float direction) ||
                !sunDraft.TryFloat(out float strength) || !ambientDraft.TryFloat(out float fill) ||
                !validBounce || !validScreen || !fogDraft.TryFloat(out float mist) ||
                !exposureDraft.TryFloat(out float brightness) || giMode.SelectedIndex < 0 || skyPreset.SelectedIndex < 0)
            {
                Warn("请检查环境与光照中的数值或表达式。");
                return null;
            }
            var draft = new BuildSettings
            {
                Packages = packageDraft,
                Lighting = new LightingSettings
                {
                    VirtualGeometry = geometry, GeometryError = pixels, GeometryPages = pages,
                    RealtimeGI = realtime, Sky = sky.IsChecked == true,
                    Reflections = reflections.IsChecked == true, HardwareRayTracing = hardware.IsChecked == true,
                    ScreenGI = screenGI.IsChecked == true, Denoise = denoise.IsChecked == true, ScreenStrength = gain,
                    SkyPreset = skyPreset.SelectedIndex, Shadows = shadows.IsChecked == true, RayTracedShadows = softShadows.IsChecked == true,
                    SunElevation = sunHeight, SunAzimuth = direction, SunIntensity = strength,
                    Ambient = fill, Bounce = indirect, Fog = mist, Exposure = brightness
                },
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
            if (!finished && view.Lighting != draft.Lighting) { ApplyLighting(draft.Lighting); resolvedSettings = null; ShowPackages(packageDraft); }
            var mode = draft.Fullscreen ? "全屏" : $"窗口 {w} × {h}";
            summary.Text = $"{mode}   ·   最高 {draft.MaxRenderHeight}p   ·   {fps} FPS";
            ToolTip.SetTip(summary, summary.Text);
            Help(summary, "播放器预览", previewHelp);
            save.IsEnabled = packageError == null;
            export.IsEnabled = !native && hasPlayer;
            if (packageError != null) Warn("功能包依赖冲突，请在「包管理器」中查看详情。");
            else if (native) Warn("Native AOT 暂仅支持保存。试玩使用 .NET JIT。");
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
            resolvedSettings = null;
            var draft = Check();
            if (draft == null || !save.IsEnabled || (runExport && !export.IsEnabled)) return;
            try
            {
                if (runExport) draft.EnsureSupported();
                draft.Save(project.Root);
                initialLight = draft.Lighting;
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
        foreach (var field in new[] { title, width, height, executable, rate, errorPixels, pageBudget, elevation, azimuth, sun, ambient, bounce, screenStrength, fog, exposure })
            field.TextChanged += (_, _) => Check();
        async void EditPackages(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
        {
            if (Check() is not { } settings) return;
            if (await ManagePackages(dialog, settings) is { } next) packageDraft = next;
            resolvedSettings = null;
            Check();
        }
        manage.Click += EditPackages;
        packagesTab.Click += EditPackages;
        virtualGeometry.IsCheckedChanged += (_, _) => Check();
        giMode.SelectionChanged += (_, _) => Check();
        screenGI.IsCheckedChanged += (_, _) => Check();
        denoise.IsCheckedChanged += (_, _) => Check();
        reflections.IsCheckedChanged += (_, _) => Check();
        hardware.IsCheckedChanged += (_, _) => Check();
        skyPreset.SelectionChanged += (_, _) => Check();
        sky.IsCheckedChanged += (_, _) => Check();
        shadows.IsCheckedChanged += (_, _) => Check();
        softShadows.IsCheckedChanged += (_, _) => Check();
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
            var custom = original with { Lighting = new LightingSettings
            {
                VirtualGeometry = true, GeometryError = 1.5f, GeometryPages = 128,
                RealtimeGI = true, Sky = false, SkyPreset = 2, Shadows = false, SunElevation = 66.5f,
                ScreenGI = true, Denoise = false, ScreenStrength = 1.5f,
                Reflections = true, HardwareRayTracing = true,
                SunAzimuth = 19, SunIntensity = 3, Ambient = .2f, Bounce = 1.6f, Fog = .6f, Exposure = .3f
            }};
            Populate(custom);
            if (Check() != custom || view.Lighting != custom.Lighting) throw new Exception("环境设置预览与回读不一致");
            if (!HasHelp(virtualGeometry) || !HasHelp(geometryPath)) throw new Exception("虚拟几何缺少提示");
            errorPixels.Text = "33";
            if (Check() != null || save.IsEnabled) throw new Exception("未拒绝过大的屏幕误差");
            errorPixels.Text = "3/2";
            pageBudget.Text = "5/2";
            if (Check() != null || save.IsEnabled) throw new Exception("未拒绝非整数页数");
            pageBudget.Text = "64*2";
            if (Check() != custom) throw new Exception("虚拟几何表达式未正确计算");
            virtualGeometry.IsChecked = false;
            if (errorRow.IsEnabled || pagesRow.IsEnabled || view.Lighting != (custom.Lighting with { VirtualGeometry = false }))
                throw new Exception("关闭虚拟几何时未保留细节参数");
            virtualGeometry.IsChecked = true;
            if (Check() != custom || !errorRow.IsEnabled || !pagesRow.IsEnabled)
                throw new Exception("重新开启虚拟几何时丢失参数");
            if (!HasHelp(screenGI) || !HasHelp(denoise)) throw new Exception("屏幕追踪或降噪缺少提示");
            screenGI.IsChecked = false;
            if (view.Lighting != (custom.Lighting with { ScreenGI = false }) || denoise.IsEnabled || strengthRow.IsEnabled)
                throw new Exception("关闭屏幕追踪时未同步预览或禁用关联控件");
            screenGI.IsChecked = true;
            screenStrength.Text = "3.01";
            if (Check() != null || save.IsEnabled) throw new Exception("屏幕反弹强度校验未生效");
            screenStrength.Text = "3/2";
            if (Check() != custom || !denoise.IsEnabled || !strengthRow.IsEnabled)
                throw new Exception("重新开启屏幕追踪时丢失参数或表达式计算失败");
            giMode.SelectedIndex = 0;
            if (Check()?.Lighting != (custom.Lighting with { RealtimeGI = false }) ||
                bounceRow.IsEnabled || screenRow.IsEnabled || denoise.IsEnabled || strengthRow.IsEnabled)
                throw new Exception("切换实时 GI 时丢失环境参数");
            if (!hardware.IsEnabled || !HasHelp(reflections) || !HasHelp(hardware) || !HasHelp(rayPath))
                throw new Exception("轻量模式未保留独立反射控制或缺少提示");
            reflections.IsChecked = false;
            if (hardware.IsEnabled || view.Lighting is not { Reflections: false, HardwareRayTracing: true })
                throw new Exception("关闭反射时应禁用硬件选项并保留偏好");
            reflections.IsChecked = true;
            hardware.IsChecked = false;
            if (view.Lighting is not { RealtimeGI: false, Reflections: true, HardwareRayTracing: false })
                throw new Exception("软件反射预览未生效");
            elevation.Text = "90";
            if (Check() != null || save.IsEnabled) throw new Exception("太阳高度角校验未生效");
            elevation.Text = "180/4";
            if (Check()?.Lighting.SunElevation != 45) throw new Exception("太阳高度角表达式未生效");
            Populate(original);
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
        if (quality) virtualGeometry.IsChecked = true;
        if (lighting)
        {
            giMode.SelectedIndex = 1;
            screenGI.IsChecked = denoise.IsChecked = true;
            reflections.IsChecked = hardware.IsChecked = shadows.IsChecked = softShadows.IsChecked = true;
        }
        Check();
        return dialog;
    }
}
