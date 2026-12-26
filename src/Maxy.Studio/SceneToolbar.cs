using System.Numerics;
using Maxy.Rendering;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace Maxy.Studio;

// Scene view options are per view. Game cameras and project data are never modified.
sealed partial class Viewport
{
    public float VerticalFov = 44.12f, NearClip = .08f, FarClip = 300;
    public bool ShowCompass = true, ShowOutline = true, ShowCenters, SnapEnabled;
    public Vector3 MoveSnap = Vector3.One;
    public float RotateSnap = 15, ScaleSnap = .1f;
}

sealed partial class Studio
{
    const string CameraGlyph = "M1 6 H5 L7 3 H13 L15 6 H19 V17 H1 Z M6 11 A4 4 0 1 1 14 11 A4 4 0 1 1 6 11";
    const string MagnetGlyph = "M2 2 H7 V11 A3 3 0 0 0 13 11 V2 H18 V11 A8 8 0 0 1 2 11 Z M2 6 H7 M13 6 H18";
    enum SceneSheet { Camera, Grid, Snap, Gizmos, Display }
    readonly Dictionary<SceneSheet, Button> sheetButtons = [];
    readonly Border scenePopup = new()
    {
        Background = Ink("343537"), BorderBrush = Ink("18191A"), BorderThickness = new(1),
        HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
        CornerRadius = new(4), ClipToBounds = true, ZIndex = 35, Width = 342,
        BoxShadow = BoxShadows.Parse("0 5 18 2 #68000000")
    };
    SceneSheet? openSheet;
    Button snapButton = null!, handlesButton = null!;
    bool linkSnap = true;
    Action<double> sizeSceneToolbar = null!;

    void BuildSceneToolbar(StackPanel left, StackPanel right)
    {
        var focus = left.Children[2];
        var home = left.Children[3];
        left.Children.Remove(home);
        left.Children.Remove(focus);
        var responsive = new List<(Button Button, string Icon, string Text, bool Arrow)>();
        Button Add(StackPanel panel, string icon, string title, string tip, Action act, bool arrow = false)
        {
            var b = Command(icon, "", tip, act);
            responsive.Add((b, icon, title, arrow));
            panel.Children.Add(b);
            return b;
        }
        void More(StackPanel panel, SceneSheet sheet, string label)
        {
            var more = Btn("", () => ToggleSheet(sheet));
            more.Content = VectorIcon(ChevronIcon, "DBDCDF", 8);
            if (panel.Children[^1] is Button toggle) toggle.CornerRadius = new(2, 0, 0, 2);
            more.CornerRadius = new(0, 2, 2, 0);
            more.Margin = new Thickness(-1, 0, 2, 0);
            more.Height = 21; more.Width = 18; more.Padding = default;
            more.Background = Ink("47484A");
            Describe(more, label);
            sheetButtons[sheet] = more;
            panel.Children.Add(more);
        }

        left.Margin = new Thickness(4, 0, 0, 0);
        right.Margin = new Thickness(0, 0, 4, 0);
        More(left, SceneSheet.Grid, "参考网格 · 自动密度与固定间距");
        snapButton = Add(left, MagnetGlyph, "吸附", "", () =>
        {
            view.SnapEnabled = !view.SnapEnabled;
            SyncSceneToggles();
        });
        More(left, SceneSheet.Snap, "吸附 · 步长、顶点、表面");
        left.Children.Add(focus);
        left.Children.Add(home);
        responsive.Add((gridButton, GridPath, "网格", false));
        responsive.Add(((Button)home, HomeIcon, "复位", false));

        sheetButtons[SceneSheet.Display] = Add(right, DisplayGlyph, "显示", "场景显示 · 三角形、网格簇、细节层级、线框与法线   Shift+G",
            () => ToggleSheet(SceneSheet.Display), true);
        sheetButtons[SceneSheet.Camera] = Add(right, CameraGlyph, "相机", "场景相机 · 视野、裁剪与飞行",
            () => ToggleSheet(SceneSheet.Camera), true);
        handlesButton = Add(right, AxesIcon, "Gizmos", "", () =>
        {
            view.Gizmos = !view.Gizmos;
            SyncSceneToggles();
            view.InvalidateVisual();
        });
        More(right, SceneSheet.Gizmos, "Gizmos · 手柄、描边与辅助显示");
        SyncSceneToggles();

        int density = -1;
        sizeSceneToolbar = width =>
        {
            home.IsVisible = width >= 385;
            focus.IsVisible = width >= 340;
            int next = width < 465 ? 0 : width < 655 ? 1 : 2;
            if (next == density) return;
            density = next;
            bool compact = density < 2;
            foreach (var (b, glyph, text, arrow) in responsive)
            {
                b.Padding = new Thickness(compact ? 5 : 7, 1);
                bool showLabel = !compact || density == 1 && (arrow || b == handlesButton);
                var content = Caption(glyph, showLabel ? text : "", "E1E3E5", 13);
                if (arrow) content.Children.Add(VectorIcon(ChevronIcon, "DBDCDF", 8));
                b.Content = content;
            }
        };
        sizeSceneToolbar(0);
        AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (openSheet is not { } sheet || e.Source is not Visual source) return;
            var target = sheetButtons[sheet];
            if (scenePopup == source || scenePopup.IsVisualAncestorOf(source) || source == target || target.IsVisualAncestorOf(source)) return;
            CloseScenePopup();
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (openSheet == null || e.Key != Key.Escape || e.Source is TextBox or TextBlock) return;
            CloseScenePopup();
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        Deactivated += (_, _) => CloseScenePopup();
    }

    void SyncSceneToggles()
    {
        sheetButtons[SceneSheet.Display].Background = Ink(openSheet == SceneSheet.Display || view.DisplayMode != GeometryView.Shaded ? Blue : "484848");
        snapButton.Background = Ink(view.SnapEnabled ? Blue : "484848");
        sheetButtons[SceneSheet.Snap].Background = Ink(openSheet == SceneSheet.Snap || view.VertexSnap || view.SurfaceSnap ? Blue : "47484A");
        Describe(snapButton, (view.SnapEnabled ? "关闭" : "开启") + "增量吸附   ·   Ctrl 暂时反转");
        handlesButton.Background = Ink(view.Gizmos ? Blue : "484848");
        Describe(handlesButton, view.Gizmos ? "隐藏变换手柄" : "显示变换手柄");
    }

    void CloseScenePopup()
    {
        if (openSheet is not { } sheet) return;
        openSheet = null;
        sheetButtons[sheet].Background = Ink("484848");
        SyncSceneToggles();
        if (scenePopup.IsKeyboardFocusWithin) view.Focus();
        if (scenePopup.Parent is Grid root) root.Children.Remove(scenePopup);
        scenePopup.Child = null;
    }

    void ToggleSheet(SceneSheet sheet)
    {
        bool already = openSheet == sheet;
        CloseScenePopup();
        if (already || Content is not Grid root || view.GameTab) return;
        var anchor = sheetButtons[sheet];
        var at = anchor.TranslatePoint(new Point(anchor.Bounds.Width, anchor.Bounds.Height), root);
        if (at is not Point corner) return;
        openSheet = sheet;
        anchor.Background = Ink(Blue);
        var x = sheet is SceneSheet.Snap or SceneSheet.Grid ? corner.X - 80 : corner.X - scenePopup.Width;
        var y = Math.Min(corner.Y + 4, root.Bounds.Height - 335);
        scenePopup.Margin = new(Math.Clamp(x, 6, Math.Max(6, root.Bounds.Width - scenePopup.Width - 6)), Math.Max(4, y), 0, 0);
        Grid.SetRowSpan(scenePopup, root.RowDefinitions.Count);
        scenePopup.MaxHeight = Math.Max(100, root.Bounds.Height - scenePopup.Margin.Top - 6);
        scenePopup.Child = new ScrollViewer { Content = SceneSheetBody(sheet) };
        root.Children.Add(scenePopup);
    }

    Control SceneSheetBody(SceneSheet sheet)
    {
        var root = new StackPanel();
        var body = new StackPanel { Margin = new(12, 9), Spacing = 6 };
        var (icon, name) = sheet switch
        {
            SceneSheet.Display => (DisplayGlyph, "场景显示"),
            SceneSheet.Camera => (CameraGlyph, "场景相机"),
            SceneSheet.Grid => (GridPath, "参考网格"),
            SceneSheet.Snap => (MagnetGlyph, "吸附设置"),
            _ => (AxesIcon, "Gizmos  ·  辅助显示")
        };
        var close = Command("M2 2L14 14 M14 2L2 14", "", "关闭   Esc", CloseScenePopup);
        close.Background = Brushes.Transparent;
        var caption = Box(Columns("*,Auto", Caption(icon, name, "B6D7FF", 14), close), "28292B", 0);
        caption.Padding = new(12, 4, 4, 4);
        root.Children.Add(caption);
        root.Children.Add(body);
        var feedback = Label("", "FFBE85", 11);
        feedback.IsVisible = false;
        feedback.TextWrapping = TextWrapping.Wrap;
        var updates = new List<Action>();
        void Update()
        {
            foreach (var update in updates) update();
            SyncSceneToggles();
            view.InvalidateVisual();
        }

        void Heading(string text)
        {
            var row = Columns("Auto,*", Label(text, Mint, 11, true),
                new Border { Background = Ink("505256"), Height = 1, Margin = new(8, 0, 0, 0) });
            row.Margin = new(0, 2, 0, 0);
            body.Children.Add(row);
        }
        void Switch(string title, string info, Func<bool> read, Action<bool> write)
        {
            var check = new CheckBox { Content = info, MinHeight = 22, FontSize = 12, Tag = title };
            AutomationProperties.SetName(check, title + " " + info);
            updates.Add(() => check.IsChecked = read());
            check.Click += (_, _) =>
            {
                write(check.IsChecked == true);
                Update();
            };
            var label = Label(title, White, 12);
            label.Tag = title + ".Label";
            var explanation = title switch
            {
                "虚拟几何" => "只在诊断模式强制预览虚拟几何。关掉后可以对比未经简化的原始三角形。网格簇与层级模式需要此功能。",
                "几何统计" => "在场景右下角显示主视图的实际提交面数。点击记录对比后可实时比较面数差异。",
                "叠加网格" => "诊断时保留场景工具栏已开启的地面网格。不会改变游戏视图。",
                "垂直视角" => "反转自由飞行时鼠标上下移动对应的俯仰方向。水平转向保持不变。",
                "地面网格" => "在场景的 XZ 平面上显示参考线，方便估算距离。参考线不会阻挡物体，也不会出现在游戏画面里。",
                "自动密度" => "缩远时扩大每格的距离，靠近时显示更细的网格。关闭后保留当前间距，移动吸附步长不受影响。",
                "手柄吸附" => "拖动变换手柄时，以本次拖动的起点为基准按指定步长改变数值。按住 Ctrl 可临时切换吸附状态。",
                "顶点吸附" => "使用移动工具把一个网格顶点拖到另一个顶点，便于拼接边角。勾选后持续启用，也可临时按住 V。与表面吸附互斥。",
                "表面吸附" => "使用移动工具让对象贴到目标表面，适合摆放桌面道具。勾选后持续启用，也可临时按住 Ctrl + Shift。与顶点吸附互斥。",
                "变换手柄" => "在选中对象上显示可拖动的轴和旋转环。隐藏后仍可在检查器修改变换。",
                "选中描边" => "勾勒选中对象的轮廓，方便在密集场景中确认选区。只影响场景视图。",
                "对象中心" => "标记选中对象的网格包围盒中心。这个点可能偏离变换原点。",
                "方向罗盘" => "显示场景坐标轴在当前视角下的方向。移动相机时可用它辨认朝向。",
                "碰撞体" => "用线框显示游戏模块提供的碰撞形状。可用来排查模型还未接触却已发生碰撞的情况。",
                "相机视锥" => "在场景中画出游戏相机的可视范围，帮助判断哪些物体可能出现在游戏画面内。",
                "自定义 Gizmos" => "显示脚本通过 IGizmoDrawer 绘制的轨迹、范围等辅助图形。有些脚本只在选中对象时绘制。",
                _ => info
            };
            Help(label, title, explanation);
            Help(check, title, explanation);
            body.Children.Add(Columns("112,*", label, check));
        }

        TextBox Number(TextBlock label, string key, Func<float> read, Action<float> write,
                       float min, float max, float step, Func<float, bool>? valid = null)
        {
            var box = new TextBox
            {
                Tag = key, Height = 23, MinHeight = 0, MinWidth = 0, Padding = new(5, 0), FontSize = 12,
                VerticalContentAlignment = VerticalAlignment.Center, BorderThickness = new(1),
                BorderBrush = Ink("212124"), Background = Ink("252629"), CornerRadius = new(2)
            };
            AutomationProperties.SetName(box, key);
            ToolTip.SetTip(box, $"{key}    {min} – {max}\n{NumericExpression.Hint}");
            void RefreshValue() => box.Text = FormatNumber(read());
            updates.Add(RefreshValue);
            void Set(float value)
            {
                bool bounds = float.IsFinite(value) && value >= min && value <= max;
                feedback.IsVisible = !bounds || (valid != null && !valid(value));
                if (!feedback.IsVisible) write(value);
                else feedback.Text = bounds ? "远裁剪面必须大于近裁剪面" : $"{key} 的有效范围为 {min} – {max}";
                Update();
            }
            void Commit()
            {
                var text = box.Text?.Trim() ?? "";
                if (text == FormatNumber(read())) return;
                if (NumericExpression.TryFloat(text, read(), out var value)) Set(value);
                else
                {
                    feedback.Text = NumericExpression.Error;
                    feedback.IsVisible = true;
                    RefreshValue();
                }
            }
            box.LostFocus += (_, _) => Commit();
            box.KeyDown += (_, e) =>
            {
                if (e.Key is not (Key.Enter or Key.Escape)) return;
                e.Handled = true;
                if (e.Key == Key.Enter) Commit(); else { RefreshValue(); feedback.IsVisible = false; }
                view.Focus();
            };
            label.Tag = key + ".Label";
            BindNumberDrag(label, box, step, min, max, Set);
            return box;
        }
        void Scalar(string title, string unit, Func<float> read, Action<float> write,
                    float min, float max, float step, Func<float, bool>? valid = null)
        {
            var label = Label(title, White, 12);
            var input = Number(label, title, read, write, min, max, step, valid);
            var explanation = title switch
            {
                "像素误差" => "允许简化的最大投影误差。越大越容易看到远处减面。0 会请求原始细节，仍受驻留预算限制。",
                "垂直视野" => "场景相机在垂直方向能看到的角度。值越大，画面容纳的范围越广，边缘的透视感越强。仅影响透视模式。",
                "近裁剪面" => "比这个距离更靠近场景相机的部分会被裁掉。靠近模型时若表面消失，可适当调小。必须小于远裁剪面。",
                "远裁剪面" => "场景相机看不到超出此深度的部分。远处模型消失时可尝试调大。必须大于近裁剪面。",
                "飞行速度" => "按住右键并用 WASD 或 QE 导航时的基础速度。滚轮调速，按住 Shift 临时加速。不会改变玩家速度。",
                "鼠标灵敏度" => "自由飞行时鼠标移动量与相机转角的比例。设为 0.5 后，同样的鼠标位移只转动默认角度的一半。",
                "固定间距" => "相邻网格细线之间的距离。输入后自动显示网格并关闭自动密度，吸附步长保持原值。",
                "旋转" => "开启吸附后，每一步旋转的角度。输入 360/8 可让手柄每次转过八分之一圈。",
                "缩放" => "开启吸附后，手柄每一步增加或减少的缩放值。步长为 0.1 时，缩放可从 2 增至 2.1。",
                _ => title
            };
            Help(label, title, explanation, unit);
            Help(input, title, explanation, unit);
            var suffix = Label("  " + unit, Gray, 11);
            Help(suffix, title, explanation, unit);
            body.Children.Add(Columns("112,*,36", label, input, suffix));
        }
        void Triple(string name, Func<Vector3> read, Action<Vector3> write, bool steps)
        {
            var title = Label(name, White, 12);
            title.Tag = name + ".Label";
            var explanation = steps
                ? "移动手柄每一步的距离。锁定时三个轴使用相同步长，解锁后可分别设置。网格的显示间距不会随之变化。"
                : "场景相机环绕时对准的世界坐标。修改它会平移观察范围，场景对象保持原位。";
            var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3 };
            header.Children.Add(title);
            if (steps)
            {
                var chain = ProportionButton(() => linkSnap, value =>
                {
                    linkSnap = value;
                    if (value) write(new Vector3(read().X));
                    Update();
                }, "联动 XYZ 步长");
                chain.Tag = "link";
                void ExplainLink() => Help(chain, "联动移动步长", "开启时先将 X 的步长复制到 Y 和 Z。之后编辑任意一个轴，三个轴都会更新。");
                chain.Click += (_, _) => ExplainLink();
                ExplainLink();
                header.Children.Add(chain);
            }
            var triple = new Grid { ColumnDefinitions = new("*,*,*") };
            for (int i = 0; i < 3; i++)
            {
                int axis = i;
                var label = Label("XYZ"[i].ToString(), new[] { "F08E8B", "A6D885", "8CBFFF" }[i], 11, true);
                label.HorizontalAlignment = HorizontalAlignment.Center;
                void Write(float value)
                {
                    var v = read(); v[axis] = value;
                    write(steps && linkSnap ? new Vector3(value) : v);
                }
                var box = Number(label, name + "." + label.Text, () => read()[axis], Write,
                    steps ? .001f : -10000, steps ? 1000 : 10000, .01f);
                if (axis == 0) BindNumberDrag(title, box, .01f, steps ? .001f : -10000, steps ? 1000 : 10000, value => { Write(value); Update(); });
                Help(label, name + " " + label.Text, explanation, "m");
                Help(box, name + " " + label.Text, explanation, "m");
                Put(triple, Columns("16,*", label, box), axis);
            }
            Help(title, name, explanation + " 拖动此标题调整 X 轴。", "m");
            body.Children.Add(Columns("86,*", header, triple));
        }

        Action reset;
        string note;
        switch (sheet)
        {
            case SceneSheet.Display:
                Heading("着色模式");
                foreach (var style in SceneModes)
                {
                    var button = Btn("", () => { SetDisplay(style.Mode); CloseScenePopup(); });
                    button.Tag = style.Mode;
                    button.Content = Columns("26,*,Auto", VectorIcon(style.Icon, "BDDCFF", 16),
                        Label(style.Name, White, 13), Label(style.Key, Gray, 11));
                    button.HorizontalAlignment = button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                    button.Height = 29;
                    button.Focusable = true;
                    Help(button, style.Name, style.Hint);
                    updates.Add(() => button.Background = style.Mode == view.DisplayMode ? Ink(Blue) : Ink("404144"));
                    body.Children.Add(button);
                }
                Heading("仅限诊断视图");
                Switch("虚拟几何", "预览 GPU 分簇与动态减面", () => view.InspectVirtual, v => {
                    view.InspectVirtual = v;
                    if (!v && view.DisplayMode is GeometryView.Meshlets or GeometryView.Levels) SetDisplay(GeometryView.Triangles);
                    view.RefreshDisplay();
                });
                Scalar("像素误差", "px", () => view.InspectError ?? view.Lighting.GeometryError,
                    v => { view.InspectError = v; view.RefreshDisplay(); }, 0, 32, .1f);
                Switch("几何统计", "提交面数、层级和驻留情况", () => view.InspectStats, v => view.InspectStats = v);
                Switch("叠加网格", "保留已开启的参考网格", () => view.InspectGrid, v => view.InspectGrid = v);
                note = "临时预览，不修改项目画质";
                reset = () =>
                {
                    view.InspectError = null;
                    view.InspectGrid = false;
                    view.InspectStats = view.InspectVirtual = true;
                    SetDisplay(GeometryView.Shaded);
                };
                break;
            case SceneSheet.Camera:
                Heading("投影与裁剪");
                Scalar("垂直视野", "°", () => view.VerticalFov, v => view.VerticalFov = v, 10, 140, .25f);
                Scalar("近裁剪面", "m", () => view.NearClip, v => view.NearClip = v, .01f, 50, .01f, v => v < view.FarClip);
                Scalar("远裁剪面", "m", () => view.FarClip, v => view.FarClip = v, 1, 10000, 1, v => v > view.NearClip);
                Triple("观察中心", () => view.Target, v => view.Target = v, false);
                Heading("自由飞行");
                Scalar("飞行速度", "m/s", () => view.FlySpeed, v => view.FlySpeed = v, .1f, 100, .05f);
                Scalar("鼠标灵敏度", "×", () => view.LookSensitivity, v => view.LookSensitivity = v, .1f, 5, .01f);
                Switch("垂直视角", "反转鼠标 Y 轴", () => view.InvertLookY, v => view.InvertLookY = v);
                note = view.Orthographic ? "正交模式下，视野角仅影响透视投影" : "仅影响场景视图，拖动标签可调值";
                reset = () =>
                {
                    view.Reset();
                    view.VerticalFov = 44.12f; view.NearClip = .08f; view.FarClip = 300;
                    view.FlySpeed = preferences.FlySpeed; view.LookSensitivity = preferences.LookSensitivity;
                    view.InvertLookY = preferences.InvertLookY;
                };
                break;
            case SceneSheet.Grid:
                Switch("地面网格", "显示 XZ 平面参考线", () => view.GridVisible, SetSceneGrid);
                Switch("自动密度", "根据视距和视野调整间距", () => view.AutoGrid, v =>
                {
                    if (!v) view.GridUnit = view.GridSpacing;
                    view.AutoGrid = v;
                });
                Scalar("固定间距", "m", () => view.GridUnit, v =>
                {
                    view.AutoGrid = false;
                    view.GridUnit = v;
                    SetSceneGrid(true);
                }, .001f, 1000, .01f);
                var spacing = Label("", Mint, 12, true);
                updates.Add(() => spacing.Text = $"每格 {view.GridSpacing:0.###} m   ·   主线 {view.GridSpacing * 10:0.###} m");
                var spacingLabel = Label("当前间距", White, 12);
                const string spacingHelp = "显示参考网格每格的实际距离。每十格有一条主线，便于估算较大的距离。";
                Help(spacingLabel, "当前间距", spacingHelp, "m");
                Help(spacing, "当前间距", spacingHelp, "m");
                body.Children.Add(Columns("112,*", spacingLabel, spacing));
                var match = Btn("将当前间距用作 XYZ 移动步长", () =>
                {
                    view.MoveSnap = new(view.GridSpacing);
                    view.SnapEnabled = linkSnap = true;
                    Update();
                    Log($"移动吸附已开启   ·   XYZ 每步 {view.GridSpacing:0.###} m");
                });
                Help(match, "同步吸附步长", "将当前每格的距离复制到三个轴，开启吸附与步长联动。之后网格密度变化不会再次同步。");
                match.HorizontalAlignment = HorizontalAlignment.Stretch;
                body.Children.Add(match);
                note = "改变显示密度不会自动改变吸附步长";
                reset = () => { view.AutoGrid = true; view.GridUnit = 1; SetSceneGrid(preferences.ShowGrid); };
                break;
            case SceneSheet.Snap:
                Switch("手柄吸附", "按步长移动、旋转和缩放", () => view.SnapEnabled, v => view.SnapEnabled = v);
                Heading("每步增量");
                Triple("移动", () => view.MoveSnap, v => view.MoveSnap = v, true);
                Scalar("旋转", "°", () => view.RotateSnap, v => view.RotateSnap = v, .1f, 180, .5f);
                Scalar("缩放", "×", () => view.ScaleSnap, v => view.ScaleSnap = v, .001f, 10, .01f);
                Heading("几何吸附   ·   移动工具 W");
                Switch("顶点吸附", "按住 V 拖动顶点", () => view.VertexSnap, v => view.VertexSnap = v);
                Switch("表面吸附", "Ctrl + Shift 拖到表面", () => view.SurfaceSnap, v => view.SurfaceSnap = v);
                note = "勾选可常开 · Ctrl 反转增量吸附";
                reset = () => { view.MoveSnap = Vector3.One; view.RotateSnap = 15; view.ScaleSnap = .1f; view.SnapEnabled = view.VertexSnap = view.SurfaceSnap = false; linkSnap = true; };
                break;
            default:
                Switch("变换手柄", "显示移动、旋转和缩放手柄", () => view.Gizmos, v => view.Gizmos = v);
                Switch("选中描边", "沿对象外轮廓高亮", () => view.ShowOutline, v => view.ShowOutline = v);
                Switch("对象中心", "标记选中对象中心点", () => view.ShowCenters, v => view.ShowCenters = v);
                Switch("方向罗盘", "显示右上角场景坐标轴", () => view.ShowCompass, v => view.ShowCompass = v);
                Switch("地面网格", "显示参考网格", () => view.GridVisible, v => SetSceneGrid(v));
                Heading("调试绘制");
                Switch("碰撞体", "显示碰撞形状", () => view.ShowColliders, v => view.ShowColliders = v);
                Switch("相机视锥", "显示游戏相机拍摄范围", () => view.ShowFrustum, v => view.ShowFrustum = v);
                Switch("自定义 Gizmos", "显示项目的 C# 辅助图形", () => view.ShowCustomGizmos, v => view.ShowCustomGizmos = v);
                note = "辅助标记仅在场景视图中显示";
                reset = () =>
                {
                    view.ShowCompass = view.ShowOutline = view.Gizmos = true;
                    view.ShowCenters = view.ShowColliders = view.ShowFrustum = false;
                    view.ShowCustomGizmos = true;
                    SetSceneGrid(preferences.ShowGrid);
                };
                break;
        }
        body.Children.Add(feedback);
        var defaults = Btn("恢复默认", () => { reset(); feedback.IsVisible = false; Update(); });
        defaults.Height = 23; defaults.Padding = new(9, 0);
        Help(defaults, "恢复默认", sheet switch
        {
            SceneSheet.Display => "返回正常着色，清除本次预览的像素误差覆盖。",
            SceneSheet.Camera => "重置场景视角、观察中心、视野和裁剪距离。飞行速度、灵敏度及反转设置取自偏好设置。",
            SceneSheet.Grid => "恢复自动密度并按偏好设置决定是否显示地面网格，吸附步长保持不变。",
            SceneSheet.Snap => "关闭吸附并恢复联动，移动步长为 1 米，旋转为 15 度，缩放为 0.1。",
            _ => "恢复场景辅助显示，关闭碰撞体、视锥与对象中心标记。地面网格按偏好设置显示。"
        });
        var footer = Box(Columns("*,Auto", Label(note, "C1C3C7", 11), defaults), "2B2C2E", 0);
        footer.Padding = new(12, 6);
        root.Children.Add(footer);
        Update();
        return root;
    }

    void SetSceneGrid(bool show)
    {
        view.GridVisible = show;
        Describe(gridButton, show ? "隐藏地面网格" : "显示地面网格");
        gridButton.Background = Ink(show ? Blue : "484848");
    }
}
