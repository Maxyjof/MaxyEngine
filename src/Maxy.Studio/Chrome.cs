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
        Background = Ink("FB303030"),
        CornerRadius = new(9),
        BorderBrush = Ink("606060"),
        BorderThickness = new(1),
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        Padding = new(20),
        Width = 334
    };
    readonly Button back, forward;
    Border palette = null!, navigation = null!;
    static Border Divider() => new() { Background = Ink("363D4B"), Width = 1, Height = 20, Margin = new(5, 0) };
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
        button.Padding = new(6, 1); button.Height = 21; button.CornerRadius = new(1);
        ToolTip.SetTip(button, tip);
        Avalonia.Automation.AutomationProperties.SetName(button, tip);
        return button;
    }
    void Transport()
    {
        bool running = view.Game != null;
        play.Content = Caption(running ? "M2 2 H18 V18 H2 Z" : PlayPath, "", White, 13);
        play.Background = Ink(running ? "4678AD" : "494949");
        pause.IsEnabled = running;
        pause.Opacity = running ? 1 : .42; pause.Background = Ink(paused ? Blue : "494949");
        pause.Content = Caption(paused ? PlayPath : PausePath, "", White, 12);
        ToolTip.SetTip(play, running ? "停止运行   F5" : "运行项目   F5");
    }
    void Guide(bool visible)
    {
        tutorial.IsVisible = visible;
        if (!visible) { view.Focus(); return; }
        var body = new StackPanel { Spacing = 13 };
        tutorial.Child = body;
        body.Children.Add(Columns("*,Auto", Label("快速入门", White, 18, true),
            Command("M2 2 L16 16 M2 16 L16 2", "", "关闭   Esc", () => Guide(false))));
        void Step(string key, string title, string text)
        {
            var info = new StackPanel { Spacing = 4 };
            info.Children.Add(Label(title, White, 14, true));
            var note = Label(text, Gray, 12); note.TextWrapping = TextWrapping.Wrap; info.Children.Add(note);
            var number = Box(Label(key, "A7C6FF", 12, true), "293C63", 6, 4); number.VerticalAlignment = VerticalAlignment.Top;
            body.Children.Add(Columns("Auto,12,*", number, new Border(), info));
        }
        Step("01", "先看看场景", "右键拖动环绕，中键平移，滚轮缩放。选中对象后按 F 聚焦。");
        Step("02", "试着改一个对象", "点击项目面板中的预制体添加对象。用 Q 平移视角，用 W / E / R 切换移动、旋转和缩放。检查器中按 Enter 确认数值。");
        Step("03", "运行并保存", "F5 开始或停止，空格暂停。编辑完成后按 Ctrl + S 保存。左上角文件菜单可新建工程。");
        var done = Btn("返回工作区", () => Guide(false), true); done.HorizontalAlignment = HorizontalAlignment.Stretch;
        body.Children.Add(done);
    }
    void BuildRail(Grid screen)
    {
        foreach (var (name, icon, shortcut) in new[] { ("平移", "M3 9 L1 7 Q0 6 2 5 L6 9 V2 Q7 0 8 2 V7 1 Q10 0 11 1 V7 2 Q13 1 14 2 V8 5 Q16 4 17 6 V13 L14 18 H7 Z", "Q"), ("移动", MovePath, "W"), ("旋转", RotatePath, "E"), ("缩放", ScalePath, "R") })
        {
            var item = Command(icon, "", name + "   " + shortcut, () => toolShortcut(name));
            item.Tag = name; item.Height = 22; item.Width = 30; item.Padding = new(4, 2);
            rail.Children.Add(item);
        }
        palette = Box(rail, "202020", 2, 3); palette.Margin = new(6);
        palette.VerticalAlignment = VerticalAlignment.Top; palette.HorizontalAlignment = HorizontalAlignment.Left;
        screen.Children.Add(palette);
        navigation = Box(Label("右键环绕    ·    中键平移    ·    滚轮缩放", White, 11), "C4192334", 7, 5);
        navigation.IsHitTestVisible = false; navigation.Margin = new(15); navigation.VerticalAlignment = VerticalAlignment.Bottom;
        navigation.HorizontalAlignment = HorizontalAlignment.Left; screen.Children.Add(navigation);

    }
    void SetTool(string name)
    {
        view.Tool = name;
        foreach (var item in rail.Children.OfType<Button>()) item.Background = Equals(item.Tag, name) ? Ink("456783") : Ink("484848");
        view.InvalidateVisual();
    }
}
