using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Input;

namespace Maxy.Studio;

sealed partial class Studio
{
    const string PlayPath = "M4 2 L18 10 4 18 Z";
    const string PausePath = "M4 3 V17 M15 3 V17";
    const string BookPath = "M10 5 Q6 2 1 4 V17 Q6 15 10 18 Q14 15 19 17 V4 Q14 2 10 5 V18";
    const string FocusPath = "M2 7 V2 H7 M13 2 H18 V7 M18 13 V18 H13 M7 18 H2 V13 M7 10 H13 M10 7 V13";
    const string GridPath = "M2 2 H18 V18 H2 Z M2 7 H18 M2 13 H18 M7 2 V18 M13 2 V18";
    const string DiskPath = "M2 2 H14 L18 6 V18 H2 Z M6 2 V8 H13 V2 M6 18 V12 H14 V18";
    const string ExportPath = "M10 12 V1 M5 6 L10 1 15 6 M2 10 V18 H18 V10";
    const string MovePath = "M10 1 V19 M1 10 H19 M6 5 L10 1 14 5 M6 15 L10 19 14 15 M5 6 L1 10 5 14 M15 6 L19 10 15 14";
    const string RotatePath = "M2 9 A8 8 0 1 1 4 15 M2 3 V9 H8";
    const string ScalePath = "M1 11 H9 V19 H1 Z M11 9 L19 1 M11 1 H19 V9 M1 8 V1 H8 M12 19 H19 V12";
    readonly TextBlock fileState = Label("", Gray, 12);
    readonly StackPanel rail = new() { Spacing = 1 };
    readonly Border tutorial = new()
    {
        IsVisible = false,
        Background = Ink("303134"),
        CornerRadius = new(4),
        BorderBrush = Ink("55595F"),
        BorderThickness = new(1),
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        Padding = new(16, 13),
        Width = 492,
        BoxShadow = BoxShadows.Parse("0 10 30 1 #77000000")
    };
    readonly Button back, forward;
    Border palette = null!, navigation = null!;
    static Border Divider() => new() { Background = Ink("505155"), Width = 1, Height = 16, Margin = new(5, 0) };
    static StackPanel Caption(string icon, string title, string color = White, double size = 15)
    {
        var line = Row(5);
        line.Children.Add(VectorIcon(icon, color, size));
        if (title.Length > 0) line.Children.Add(Label(title, color, 12));
        return line;
    }
    static Button Command(string icon, string title, string tip, Action action, bool primary = false)
    {
        var button = Btn("", action);
        button.Content = Caption(icon, title, primary ? White : "D5D5D5", 13);
        button.Background = primary ? Ink(Blue) : Ink("484848");
        button.Padding = new(7, 1); button.Height = 21; button.CornerRadius = new(2);
        button.BorderThickness = new(0);
        ToolTip.SetTip(button, tip);
        Avalonia.Automation.AutomationProperties.SetName(button, tip);
        return button;
    }
    void Transport()
    {
        bool running = view.Game != null;
        static Control Symbol(string data, double width, double height) => new Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse(data), Stretch = Stretch.Fill, Width = width, Height = height, Fill = Ink("F0F0F0")
        };
        play.Content = running ? Symbol("M0 0 H10 V10 H0 Z", 10, 10) : Symbol(PlayPath, 10, 12);
        play.Background = Ink(running ? "336C9E" : "494949");
        pause.IsEnabled = running;
        pause.Opacity = running ? 1 : .42; pause.Background = Ink(paused ? Blue : "494949");
        pause.Content = Symbol("M0 0 H3 V11 H0 Z M7 0 H10 V11 H7 Z", 10, 11);
        advance.Content = Symbol("M0 0 L9 6 L0 12 Z M10 0 H12 V12 H10 Z", 12, 12);
        void Describe(Button button, string tip)
        {
            ToolTip.SetTip(button, tip);
            Avalonia.Automation.AutomationProperties.SetName(button, tip);
        }
        Describe(play, (running ? "停止运行" : "运行项目") + "    Ctrl + P  /  F5");
        Describe(pause, (paused ? "继续" : "暂停") + "    Ctrl + Shift + P");
        Describe(advance, "单帧步进    Ctrl + Alt + P");
    }
    void Guide(bool visible)
    {
        tutorial.IsVisible = visible;
        if (!visible) { view.Focus(); return; }
        var body = new StackPanel { Spacing = 6 };
        tutorial.Child = body;
        body.Children.Add(Columns("*,Auto", Label("快速入门", White, 16, true),
            Command("M2 2 L16 16 M2 16 L16 2", "", "关闭   Esc", () => Guide(false))));
        void Heading(string title)
        {
            var group = Columns("Auto,*", Label(title, "96BFE7", 12, true),
                new Border { Background = Ink("484C50"), Height = 1, Margin = new(9, 0, 0, 0) });
            group.Margin = new(0, 5, 0, 1);
            body.Children.Add(group);
        }
        void Shortcut(string keys, string action)
        {
            var key = Box(Label(keys, "E1E3E7", 12), "232528", 0, 3);
            key.Padding = new(7, 2);
            key.HorizontalAlignment = HorizontalAlignment.Left;
            body.Children.Add(Columns("184,*", key, Label(action, White, 12)));
        }
        Heading("场景导航");
        Shortcut("右键 + WASD / Q E", "透视下按住右键环视，平移或下降、上升");
        Shortcut("右键 + Shift / 滚轮", "飞行时加速 / 调整速度");
        Shortcut("Alt + 左键 / 中键", "环绕 / 平移");
        Shortcut("Alt + 右键 / 滚轮", "拖动缩放 / 滚动缩放");
        Heading("编辑对象");
        Shortcut("Q / W / E / R", "手形工具 / 移动 / 旋转 / 缩放");
        Shortcut("F / 双击层级对象", "聚焦选中对象");
        Shortcut("Enter / Esc", "检查器中确认 / 取消输入，失焦也会确认");
        Shortcut("Ctrl + D / Ctrl + S", "复制选中对象 / 保存场景");
        Heading("试玩");
        Shortcut("Ctrl + P / F5", "运行或停止，停止时还原临时修改");
        Shortcut("Ctrl + Shift + P", "暂停或继续");
        Shortcut("Ctrl + Alt + P", "单帧步进");
        var done = Btn("返回工作区", () => Guide(false), true); done.HorizontalAlignment = HorizontalAlignment.Stretch;
        done.Margin = new(0, 6, 0, 0);
        body.Children.Add(done);
    }
    void BuildRail(Grid screen)
    {
        foreach (var (name, icon, shortcut) in new[] { ("平移", "M3 9 L1 7 Q0 6 2 5 L6 9 V2 Q7 0 8 2 V7 1 Q10 0 11 1 V7 2 Q13 1 14 2 V8 5 Q16 4 17 6 V13 L14 18 H7 Z", "Q"), ("移动", MovePath, "W"), ("旋转", RotatePath, "E"), ("缩放", ScalePath, "R") })
        {
            var item = Command(icon, "", (shortcut == "Q" ? "手形工具" : name) + "   " + shortcut, () => toolShortcut(name));
            item.Tag = name; item.Height = 25; item.Width = 30; item.Padding = new(4, 2);
            rail.Children.Add(item);
        }
        palette = Box(rail, "282A2D", 2, 4); palette.Margin = new(8);
        palette.BoxShadow = BoxShadows.Parse("0 2 5 0 #52000000");
        palette.VerticalAlignment = VerticalAlignment.Top; palette.HorizontalAlignment = HorizontalAlignment.Left;
        screen.Children.Add(palette);
        navigation = Box(Label("透视飞行  右键 + WASD / QE     环绕  Alt + 左键     F1 帮助", White, 11), "DC272B30", 0, 3);
        navigation.Padding = new(9, 5);
        navigation.IsHitTestVisible = false; navigation.Margin = new(9); navigation.VerticalAlignment = VerticalAlignment.Bottom;
        navigation.HorizontalAlignment = HorizontalAlignment.Left; screen.Children.Add(navigation);

    }
    void SetTool(string name)
    {
        view.Tool = name;
        foreach (var item in rail.Children.OfType<Button>()) item.Background = Equals(item.Tag, name) ? Ink("376C9C") : Ink("414347");
        view.InvalidateVisual();
    }
}
