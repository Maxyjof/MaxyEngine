using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace Maxy.Studio;

// These values belong to the editor installation. A game project may not opt in to MCP.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record EditorPreferences(
    float FlySpeed = 6, float LookSensitivity = 1, bool InvertLookY = false, bool ShowGrid = false,
    int DebounceMs = 90, string RiderPath = "", bool McpEnabled = false, bool McpAllowEdits = false)
{
    internal void Validate()
    {
        if (!float.IsFinite(FlySpeed) || FlySpeed is < .1f or > 100)
            throw new InvalidDataException("场景视图中的飞行速度应为 0.1–100。");
        if (!float.IsFinite(LookSensitivity) || LookSensitivity is < .1f or > 5)
            throw new InvalidDataException("场景视图中的鼠标灵敏度应为 0.1–5。");
        if (DebounceMs is < 30 or > 2000)
            throw new InvalidDataException("脚本合并等待时间应为 30–2000 毫秒的整数。");
        if (RiderPath == null || (RiderPath.Length > 0 &&
            (!Path.IsPathFullyQualified(RiderPath) || !RiderPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))))
            throw new InvalidDataException("请选择 Rider 可执行文件的完整路径，或留空自动检测。");
        if (McpAllowEdits && !McpEnabled)
            throw new InvalidDataException("未开启 MCP，不能允许编辑。");
    }

    internal static EditorPreferences Load(string file)
    {
        if (!File.Exists(file)) return new();
        var value = JsonSerializer.Deserialize<EditorPreferences>(File.ReadAllText(file))
            ?? throw new InvalidDataException("偏好设置不能为空。");
        value.Validate();
        return value;
    }

    internal void Save(string file)
    {
        Validate();
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporary, file, true);
        }
        finally { File.Delete(temporary); }
    }
}

sealed partial class Studio
{
    static string PreferencesPath => Path.Combine(Program.Root, ".maxy", "preferences.json");
    EditorPreferences preferences = new();
    readonly Button gridButton;
    string? preferenceError;

    void LoadPreferences()
    {
        try { preferences = EditorPreferences.Load(PreferencesPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            preferences = new();
            preferenceError = "偏好设置无法读取。点击「恢复默认值」后保存可修复。";
            Log(preferenceError + "  " + ex.Message, LogLevel.Error, ex.ToString());
        }
        ApplyPreferences(null);
    }

    void ApplyPreferences(EditorPreferences? previous)
    {
        if (previous?.FlySpeed != preferences.FlySpeed) view.FlySpeed = preferences.FlySpeed;
        if (previous?.LookSensitivity != preferences.LookSensitivity) view.LookSensitivity = preferences.LookSensitivity;
        if (previous?.InvertLookY != preferences.InvertLookY) view.InvertLookY = preferences.InvertLookY;
        if (previous?.ShowGrid != preferences.ShowGrid)
        {
            view.GridVisible = preferences.ShowGrid;
            Describe(gridButton, view.GridVisible ? "隐藏地面网格" : "显示地面网格");
            gridButton.Background = Ink(view.GridVisible ? Blue : "484848");
            view.InvalidateVisual();
        }
        debounce.Interval = TimeSpan.FromMilliseconds(preferences.DebounceMs);
        if (previous == null || previous.McpEnabled != preferences.McpEnabled ||
            previous.McpAllowEdits != preferences.McpAllowEdits || (preferences.McpEnabled && bridge == null))
            ConfigureMcp();
    }

    void ShowPreferences() => _ = PreferencesWindow().ShowDialog(this);

    async Task VerifyPreferences(string dir)
    {
        // Use the ordinary controls but never change the user's editor installation.
        foreach (var section in new[] { "scene", "scripts", "mcp" })
        {
            var window = PreferencesWindow(section);
            var closed = window.ShowDialog(this);
            try
            {
                await Task.Delay(130);
                await VerifySettingNumbers(window, section switch { "scene" => 2, "scripts" => 1, _ => 0 });
                using var capture = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height));
                CheckAlignment(window, section);
                capture.Render(window);
                capture.Save(Path.Combine(dir, $"preferences-{section}.png"), new PngBitmapEncoderOptions());
            }
            finally { window.Close(); await closed; }
        }
    }

    Window PreferencesWindow(string? verify = null)
    {
        var dialog = new Window
        {
            FontFamily = FontFamily, Icon = Icon, Title = "偏好设置  —  Maxy",
            Width = 782, Height = 492, MinWidth = 664, MinHeight = 414,
            Background = Ink(PanelColor), WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false
        };
        static TextBox Field(string hint = "") => new()
        {
            PlaceholderText = hint, Height = 25, MinHeight = 0, MinWidth = 0,
            Padding = new(7, 0), VerticalContentAlignment = VerticalAlignment.Center,
            BorderThickness = default, CornerRadius = new(2), Background = Ink(Inset),
            Foreground = Ink(White), FontSize = 12
        };
        static TextBlock Info(string value, string color = Gray)
        {
            var note = Label(value, color, 12);
            note.TextWrapping = TextWrapping.Wrap;
            return note;
        }
        static CheckBox Check(string text) => new() { Content = text, FontSize = 12, MinHeight = 25 };
        static Button ActionButton(string title, Action run, bool primary = false)
        {
            var button = Btn(title, run, primary);
            button.Focusable = true;
            button.MinWidth = 68;
            button.Height = 27;
            button.Padding = new(10, 0);
            return button;
        }
        static StackPanel Section(StackPanel body, string title)
        {
            var header = Box(Label(title, White, 12, true), "454545", 0);
            header.Padding = new(18, 5);
            header.BorderBrush = Ink(Inset);
            header.BorderThickness = new(0, 1);
            body.Children.Add(header);
            var content = new StackPanel { Margin = new(24, 10, 20, 14), Spacing = 6 };
            body.Children.Add(content);
            return content;
        }
        static void Line(StackPanel stack, string name, string explanation, Control input)
        {
            var line = SettingRow("134,*", name, explanation, input);
            line.MinHeight = 24;
            stack.Children.Add(line);
        }
        var filter = Field("搜索设置    Ctrl + F");
        Help(filter, "搜索设置", "按 Ctrl + F 聚焦搜索框。清空关键词可恢复全部分类。");
        filter.Margin = new(10, 11);
        filter.Background = Ink("222222");
        var nav = new StackPanel { Spacing = 1 };
        var blank = Info("未找到匹配项");
        blank.Margin = new(14, 8);
        var side = new Grid { RowDefinitions = new("Auto,*,Auto") };
        Put(side, filter, 0);
        Put(side, nav, 0, 1);
        Put(side, blank, 0, 1);
        var scope = Info("本机  /  所有项目", "AAAAAA");
        scope.Margin = new(14, 13);
        Put(side, scope, 0, 2);
        var border = Box(side, "303030", 0);
        border.BorderBrush = Ink(Dark);
        border.BorderThickness = new(0, 0, 1, 0);
        var frame = new Grid { RowDefinitions = new("47,*") };
        var content = new ScrollViewer();
        var caption = Label("", White, 16, true);
        caption.Margin = new(18, 0);
        Put(frame, caption, 0);
        Put(frame, content, 0, 1);
        var root = new Grid { RowDefinitions = new("*,Auto") };
        Put(root, Columns("176,*", border, frame), 0);
        dialog.Content = root;

        var scene = new StackPanel();
        var fly = Field();
        var look = Field();
        var invert = Check("反转鼠标 Y 轴");
        var grid = Check("默认显示地面网格");
        var camera = Section(scene, "场景视图默认值");
        camera.Children.Add(NumberSetting("飞行速度", "场景相机的默认移动速度。按住右键滚动滚轮可临时调整当前视图。", fly, "m/s", .05f, .1f, 100));
        camera.Children.Add(NumberSetting("鼠标灵敏度", "控制鼠标移动相同距离时场景相机转过的角度。数值越大，转向越快。", look, "倍", .01f, .1f, 5));
        Line(camera, "垂直视角", "反转场景相机上下观察的方向，不影响游戏内相机。", invert);
        Line(camera, "网格", "决定场景视图默认是否显示地面参考线。隐藏网格不会关闭吸附。", grid);
        camera.Children.Add(Info("左右拖动参数名可微调数值。场景工具栏中的相机调整只影响当前视图。"));
        var keys = Section(scene, "常用导航");
        Line(keys, "自由飞行", "在透视视图按住右键转向，用 WASD 移动，Q 和 E 控制升降。", Info("透视模式下按住右键，W A S D 移动，Q 下降，E 上升"));
        Line(keys, "调整速度", "按住 Shift 临时加速。按住右键滚动滚轮调整当前视图的飞行速度。", Info("Shift 加速，按住右键滚动滚轮调速"));
        Line(keys, "环绕 / 平移", "按住 Alt 拖动左键围绕焦点旋转。拖动中键可保持观察方向移动视野。", Info("Alt + 左键拖动环绕，中键拖动平移"));
        Line(keys, "聚焦选中对象", "选中对象后在场景视图按 F，将视野移到对象附近。", Info("F"));

        var scripts = new StackPanel();
        var rider = Field("自动检测 JetBrains Rider");
        var browse = ActionButton("浏览…", () => { });
        var tools = Section(scripts, "外部工具");
        const string riderHelp = "选择 Rider 可执行文件。留空时依次检查 MAXY_RIDER、系统 PATH 和 Windows 安装记录。";
        Help(rider, "Rider 路径", riderHelp);
        Help(browse, "浏览", "从本机选择 Rider 可执行文件。");
        Line(tools, "Rider 路径", riderHelp, Columns("*,7,Auto", rider, new Border(), browse));
        var detected = Info("", "A9BDD4");
        Line(tools, "实际使用", "编辑器打开脚本时使用的 Rider 程序位置。未手动指定时显示自动检测结果。", detected);
        tools.Children.Add(Info("路径留空时，依次检测 MAXY_RIDER、系统 PATH 和 Windows 安装记录。"));
        var debounceField = Field();
        var speedDraft = new DraftNumber(fly, false);
        var lookDraft = new DraftNumber(look, false);
        var delayDraft = new DraftNumber(debounceField);
        var compilation = Section(scripts, "脚本编译");
        compilation.Children.Add(NumberSetting("合并等待时间", "最后一次脚本变化后等待多久再编译。连续保存多个文件时可适当增大。按 F5 可直接检查最新代码。", debounceField, "毫秒", 1, 30, 2000));
        compilation.Children.Add(Info("保存脚本后，编辑器会短暂等待，将连续变化合并为一次编译。按 Ctrl + P 或 F5 可直接检查最新代码。"));
        compilation.Children.Add(Info("试玩期间的修改会在停止后加载。"));

        var automation = new StackPanel();
        var enabled = Check("允许本机 MCP 客户端连接");
        var allow = Check("允许客户端修改编辑器内容");
        var access = Section(automation, "本地访问");
        Line(access, "MCP 服务", "允许本机 MCP 客户端连接打开的编辑器。关闭后仍可使用独立命令行工具。", enabled);
        Line(access, "编辑权限", "开启后，已连接的客户端可以修改编辑器内容。此偏好适用于本机的所有项目，请仅允许可信客户端访问。", allow);
        var notice = Info("");
        access.Children.Add(notice);
        var session = Section(automation, "当前会话");
        var connection = Info(McpStatus, "B6CEE9");
        Line(session, "服务状态", "显示本窗口 MCP 服务的实时状态。修改访问设置后需保存才能生效。", connection);
        Line(session, "指定此窗口", "同时打开多个编辑器时，用此命令指定当前进程。重启编辑器后进程编号可能变化。", Info($"Maxy.Mcp --pid {Environment.ProcessId}"));
        Line(session, "当前项目", "连接此编辑器窗口的客户端将访问这里显示的项目。", Info(project.Name));
        Line(session, "自定义技能", "用 --skills 指向技能根目录。每个子目录放一份 SKILL.md，供客户端读取操作说明。", Info("启动工具时添加 --skills <目录>，每个技能子目录包含 SKILL.md。"));
        var mcpDirectory = Path.Combine(Program.Root, "Tools", "Mcp");
        var skills = Path.Combine(mcpDirectory, "Skills");
        var clients = Row(6);
        async void CopyConfig()
        {
            try
            {
                var app = Path.Combine(mcpDirectory, "Maxy.Mcp.exe");
                if (!File.Exists(app)) throw new FileNotFoundException("未安装 MCP 工具");
                var args = new List<string>();
                if (!allow.IsChecked.GetValueOrDefault() || enabled.IsChecked != true) args.Add("--read-only");
                if (Directory.Exists(skills)) args.AddRange(["--skills", skills]);
                var json = JsonSerializer.Serialize(new { mcpServers = new { maxy = new { command = app, args } } }, new JsonSerializerOptions { WriteIndented = true });
                var clipboard = dialog.Clipboard ?? throw new InvalidOperationException("剪贴板不可用");
                await clipboard.SetTextAsync(json);
                notice.Text = args.Contains("--read-only") ? "已复制只读客户端配置。" : "已复制可编辑客户端配置。";
            }
            catch (Exception ex) { notice.Text = ex.Message; }
        }
        clients.Children.Add(ActionButton("复制 MCP 配置", CopyConfig));
        clients.Children.Add(ActionButton("打开技能目录", () =>
        {
            try
            {
                if (!Directory.Exists(skills)) throw new DirectoryNotFoundException("未找到技能目录");
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(skills) { UseShellExecute = true });
            }
            catch (Exception ex) { notice.Text = ex.Message; }
        }));
        Help(clients.Children[0], "复制 MCP 配置", "按当前访问选项生成客户端配置并复制到剪贴板。关闭服务或编辑权限时生成只读配置。");
        Help(clients.Children[1], "打开技能目录", "在文件管理器中查看随编辑器安装的 MCP 技能。");
        Line(session, "客户端", "将配置复制到 MCP 客户端，或打开存放技能说明的目录。", clients);
        session.Children.Add(Info("保存后生效。请只允许可信的本机客户端访问。", "ADBACB"));
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => connection.Text = McpStatus;
        dialog.Opened += (_, _) => timer.Start();
        dialog.Closed += (_, _) => timer.Stop();

        var sections = new List<(string Title, string Search, Button Button, StackPanel Body)>();
        void SelectPage(int selected)
        {
            for (int i = 0; i < sections.Count; i++)
                sections[i].Button.Background = i == selected ? Ink(Blue) : Brushes.Transparent;
            caption.Text = selected < 0 ? "未找到设置" : sections[selected].Title;
            content.Content = selected < 0 ? null : sections[selected].Body;
            content.Offset = default;
        }
        void AddPage(string title, string icon, string keywords, StackPanel body)
        {
            var index = sections.Count;
            var button = Btn("", () => SelectPage(index));
            button.Content = Columns("25,*", VectorIcon(icon, White, 14), Label(title, White, 12));
            button.HorizontalAlignment = button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Padding = new(14, 0);
            button.CornerRadius = new(0);
            button.Focusable = true;
            button.Height = 31;
            sections.Add((title, title + " " + keywords, button, body));
            nav.Children.Add(button);
        }
        AddPage("场景视图", SceneIcon, "Scene 场景相机 飞行速度 鼠标灵敏度 网格 垂直视角 反转鼠标 Y 轴 常用导航 自由飞行 调整速度 环绕 平移 聚焦选中对象 WASD", scene);
        AddPage("脚本与工具", "M6 4 L1 10 6 16 M14 4 L19 10 14 16 M12 1 L8 19", "Rider 路径 脚本编译 合并等待时间 防抖 C# 外部工具", scripts);
        AddPage("MCP 连接", "M5 1 V7 M15 1 V7 M2 7 H18 V10 Q18 16 10 16 Q2 16 2 10 Z M10 16 V20", "自动化 本地访问 客户端 编辑权限 当前会话 进程 指定此窗口 服务状态 自定义技能 --skills --pid", automation);
        void Filter()
        {
            var text = filter.Text?.Trim() ?? "";
            foreach (var section in sections)
                section.Button.IsVisible = section.Search.Contains(text, StringComparison.OrdinalIgnoreCase);
            var active = sections.FindIndex(s => s.Button.IsVisible && s.Body == content.Content);
            if (active < 0) active = sections.FindIndex(s => s.Button.IsVisible);
            blank.IsVisible = active < 0;
            SelectPage(active);
        }
        filter.TextChanged += (_, _) => Filter();
        Filter();

        var message = Info("");
        message.Margin = new(0, 0, 8, 0);
        var actions = Row(6);
        var reset = ActionButton("恢复默认值", () => { });
        var cancel = ActionButton("取消", () => dialog.Close());
        var save = ActionButton("保存", () => { }, true);
        actions.Children.Add(reset);
        actions.Children.Add(cancel);
        actions.Children.Add(save);
        var footer = Box(Columns("*,Auto", message, actions), "303030", 10);
        footer.BorderBrush = Ink(Dark);
        footer.BorderThickness = new(0, 1, 0, 0);
        Put(root, footer, 0, 1);

        var autoRider = FindRider();
        var error = preferenceError;
        void Populate(EditorPreferences p)
        {
            speedDraft.Reset(p.FlySpeed);
            lookDraft.Reset(p.LookSensitivity);
            invert.IsChecked = p.InvertLookY;
            grid.IsChecked = p.ShowGrid;
            rider.Text = p.RiderPath;
            delayDraft.Reset(p.DebounceMs);
            enabled.IsChecked = p.McpEnabled;
            allow.IsChecked = p.McpAllowEdits;
        }
        void Warn(string text)
        {
            save.IsEnabled = false;
            message.Foreground = Ink("F5C47C");
            message.Text = text;
            ToolTip.SetTip(message, text);
        }
        EditorPreferences? Draft()
        {
            bool server = enabled.IsChecked == true;
            allow.IsEnabled = server;
            if (!server) allow.IsChecked = false;
            bool writable = allow.IsChecked == true;
            notice.Foreground = Ink(writable ? "F5C47C" : Gray);
            notice.Text = writable ? "允许自动化工具修改当前项目。此权限对本机上此编辑器打开的所有项目生效。"
                : server ? "只读模式。客户端可以查询编辑器状态，不能修改场景。"
                : "关闭连接时，命令行工具仍可独立操作磁盘上的项目。";
            string path = rider.Text?.Trim().Trim('"') ?? "";
            detected.Text = path.Length > 0 ? path : autoRider ?? "未检测到 Rider，请手动选择。";
            if (error != null) { Warn(error); return null; }
            if (!speedDraft.TryFloat(out var speed) || !lookDraft.TryFloat(out var sensitivity))
            {
                Warn("请检查飞行速度和鼠标灵敏度的数值表达式。");
                return null;
            }
            if (!delayDraft.TryInt(out var ms)) { Warn("合并等待时间的计算结果必须是整数。"); return null; }
            var draft = new EditorPreferences(speed, sensitivity, invert.IsChecked == true, grid.IsChecked == true,
                ms, path, server, writable);
            try { draft.Validate(); }
            catch (InvalidDataException ex) { Warn(ex.Message); return null; }
            if (path.Length > 0 && !File.Exists(path)) { Warn("找不到 Rider，请重新选择或清空路径。"); return null; }
            message.Text = draft != preferences ? "更改尚未保存" : "偏好设置仅保存在本机";
            ToolTip.SetTip(message, PreferencesPath);
            message.Foreground = Ink(Gray);
            save.IsEnabled = true;
            return draft;
        }
        void SaveDraft()
        {
            if (Draft() is not { } draft || verify != null) return;
            try { draft.Save(PreferencesPath); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                Warn(ex.Message);
                save.IsEnabled = true;
                return;
            }
            var previous = preferences;
            preferences = draft;
            preferenceError = null;
            ApplyPreferences(previous);
            Log("已保存本机偏好设置");
            dialog.Close();
        }
        Populate(preferences);
        foreach (var field in new[] { fly, look, rider, debounceField })
            field.TextChanged += (_, _) => Draft();
        foreach (var box in new[] { invert, grid, allow, enabled })
            box.IsCheckedChanged += (_, _) => Draft();
        browse.Click += async (_, _) =>
        {
            try
            {
                var files = await dialog.StorageProvider.OpenFilePickerAsync(new()
                {
                    Title = "选择 Rider 可执行文件",
                    FileTypeFilter = [new FilePickerFileType("Rider") { Patterns = ["*.exe"] }]
                });
                using var first = files.FirstOrDefault();
                if (first?.TryGetLocalPath() is string path) rider.Text = path;
            }
            catch (Exception ex) { Warn(ex.GetBaseException().Message); }
        };
        reset.Click += (_, _) => { error = null; Populate(new()); Draft(); };
        ToolTip.SetTip(reset, "重置全部分类，保存后生效");
        save.Click += (_, _) => SaveDraft();
        dialog.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) dialog.Close();
            else if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.F) { filter.Focus(); filter.SelectAll(); }
            else if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.S) SaveDraft();
            else return;
            e.Handled = true;
        };
        if (verify != null)
        {
            error = null;
            Populate(new());
            fly.Text = "*=2";
            look.Text = "sin(pi/2)";
            debounceField.Text = "+=30";
            if (Draft() is not { FlySpeed: 12, LookSensitivity: 1, DebounceMs: 120 } || Draft()?.FlySpeed != 12)
                throw new Exception("Preference expression drift");
            fly.Text = "NaN";
            if (Draft() != null || save.IsEnabled) throw new InvalidOperationException("飞行速度校验失败");
            Populate(new() { McpEnabled = true, McpAllowEdits = true });
            if (Draft()?.McpAllowEdits != true) throw new InvalidOperationException("MCP 权限校验失败");
            enabled.IsChecked = false;
            if (Draft()?.McpAllowEdits != false || allow.IsEnabled) throw new InvalidOperationException("未撤销 MCP 编辑权限");
            filter.Text = "Rider";
            Filter();
            if (content.Content != scripts) throw new InvalidOperationException("偏好搜索失败");
            filter.Text = "";
            Filter();
            Populate(preferences);
            error = preferenceError;
            SelectPage(verify switch { "mcp" => 2, "scripts" => 1, _ => 0 });
        }
        Draft();
        return dialog;
    }
}
