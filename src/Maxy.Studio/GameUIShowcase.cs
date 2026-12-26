using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Maxy.Presentation;
using UI = Maxy.Runtime.GameUI;

namespace Maxy.Studio;

sealed partial class Studio
{
    // Capture the same lambda that drives the preview. Copied code cannot drift from the demo.
    static (Func<UI.Root> Create, string Code) GameUISample(Func<UI.Root> build,
        [CallerArgumentExpression(nameof(build))] string source = "")
    {
        var lines = source[source.IndexOf('{')..].ReplaceLineEndings("\n").Split('\n');
        int indent = lines[^1].Length - 1;
        var body = string.Join('\n', lines.Select((line, i) => i == 0 || line.Length < indent ? line : line[indent..]));
        return (build, "// 在文件顶部添加 using UI = Maxy.Runtime.GameUI;\n" +
            "// 将下面的成员放入实现 Maxy.Runtime.IGameUI 的试玩会话类。\n" +
            "public UI.Root Interface { get; } = BuildGameUI();\n\nstatic UI.Root BuildGameUI()\n" + body);
    }

    async void OpenUIShowcase()
    {
        try { await ShowUIShowcase(); }
        catch (Exception e) { Log(e.GetBaseException().Message, LogLevel.Error); }
    }

    async Task ShowUIShowcase(string? dir = null)
    {
        var menu = GameUISample(() =>
        {
            var name = new UI.Input("小满", "角色名");
            string[] paths = ["海岸", "森林", "雪峰"];
            var route = new UI.Dropdown(paths);
            var guide = new UI.Toggle("显示路线提示", true);
            var meter = new UI.Progress(65, 100);
            var speed = new UI.Label("行进速度    65%");
            var slider = new UI.Slider(65, 0, 100, value =>
            {
                speed.Text = $"行进速度    {value:0}%";
                meter.Value = value;
            });
            var info = new UI.Label("准备就绪") { Color = "#91DECA" };
            var start = new UI.Button("出发", () =>
            {
                var hint = guide.Value ? "开启" : "关闭";
                info.Text = $"{name.Value} · {paths[route.Index]} · 提示{hint}";
            });
            var form = new UI.Column(
                new UI.Label("探索路线") { Bold = true, FontSize = 19 },
                new UI.Label("角色名"), name,
                new UI.Label("目的地"), route,
                speed, slider, meter, guide, start, info)
                { Width = 268, Spacing = 8 };
            return new UI.Root(new UI.Panel(UI.Anchor.Center, form)
                { Padding = 20 });
        });
        var score = GameUISample(() =>
        {
            var count = new UI.Label("水晶    0 / 6") { Bold = true };
            var bar = new UI.Progress(0, 6);
            var collect = new UI.Button("拾取", () =>
            {
                bar.Value++;
                count.Text = bar.Value == 6
                    ? "已收集全部水晶"
                    : $"水晶    {bar.Value} / 6";
            });
            var reset = new UI.Button("重置", () =>
            {
                bar.Value = 0;
                count.Text = "水晶    0 / 6";
            });
            return new UI.Root(
                new UI.Panel(UI.Anchor.TopLeft,
                    new UI.Column(count, bar) { Width = 154 }),
                new UI.Panel(UI.Anchor.BottomCenter,
                    new UI.Row(collect, reset)));
        });
        var window = new Window
        {
            Title = "游戏 UI 控件", Icon = Icon, FontFamily = FontFamily, Background = Ink(Dark),
            Width = 1000, Height = 634, MinWidth = 840, MinHeight = 550, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var shell = new Grid { RowDefinitions = new("47,*,45") };
        window.Content = shell;
        var canvas = new GameCanvas { MinHeight = 435, MinWidth = 340 };
        var preview = new Grid { RowDefinitions = new("40,*"), Background = Ink("333438") };
        var codeArea = new Grid { RowDefinitions = new("40,*"), Background = Ink("333438") };
        var code = new TextBlock
        {
            Foreground = Ink("D6E5F5"), FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"),
            FontSize = 13, LineHeight = 20, Margin = new(17,12)
        };
        var source = new ScrollViewer
        {
            Content = code, Background = Ink("222427"),
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
        };
        var notice = Label("", Gray, 12);
        notice.TextTrimming = TextTrimming.CharacterEllipsis;
        var tabs = Row(4);
        var samples = new[] { menu, score };
        int current = 0;
        void Select(int index)
        {
            current = index;
            for (int i = 0; i < tabs.Children.Count; i++)
                ((Button)tabs.Children[i]).Background = Ink(index == i ? Blue : "414246");
            canvas.Bind(samples[index].Create());
            canvas.Refresh();
            code.Text = samples[index].Code;
            source.Offset = default;
            notice.Text = index == 0
                ? "调整速度、输入名称并点击出发。示例仅在当前窗口中运行。"
                : "点击拾取，观察左上角的计数与进度。缩放窗口可测试锚点。";
        }
        tabs.Children.Add(Btn("交互菜单", () => Select(0)));
        tabs.Children.Add(Btn("计分面板", () => Select(1)));
        var reset = Btn("重新演示", () => Select(current));
        var heading = Columns("*,Auto,18,Auto", Caption(GridPath, "游戏 UI 控件", White, 16), tabs, new Border(), reset);
        heading.Margin = new(14,8);
        Put(shell, Box(heading, "393A3D", 0), 0);
        var playTitle = Columns("*,Auto", Caption(PlayPath, "实时预览", White, 14), Label("GameCanvas", Gray, 12));
        playTitle.Margin = new(15,0);
        Put(preview, playTitle, 0);
        var stage = new ScrollViewer
        {
            Content = canvas,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            Background = Ink("454F5B")
        };
        Put(preview, stage, 0, 1);
        var copy = Btn("复制 C# 代码", async () =>
        {
            try
            {
                var clipboard = window.Clipboard ?? throw new InvalidOperationException("剪贴板不可用");
                await clipboard.SetTextAsync(samples[current].Code);
                notice.Text = "已复制成员代码。请按开头注释添加 UI 别名和 IGameUI 接口。";
            }
            catch (Exception e) { notice.Text = e.GetBaseException().Message; }
        }, true);
        var codeTitle = Columns("*,Auto", Caption(CodeIcon, "示例代码", White, 14), copy);
        codeTitle.Margin = new(15,5,11,5);
        Put(codeArea, codeTitle, 0);
        Put(codeArea, source, 0, 1);
        Put(shell, Columns("0.43*,1,0.57*", preview, new Border(), codeArea), 0, 1);
        Put(shell, Box(Columns("*,Auto", notice, Btn("关闭", window.Close)), "333438", 9), 0, 2);
        window.KeyDown += (_, e) => { if (e.Key == Key.Escape) window.Close(); };
        Select(0);
        var closed = window.ShowDialog(this);
        if (dir != null)
        {
            try
            {
                await Task.Delay(200);
                var controls = ((StackPanel)((Border)canvas.Children.Single()).Child!).Children;
                controls.OfType<TextBox>().Single().Text = "阿澄";
                controls.OfType<ComboBox>().Single().SelectedIndex = 1;
                controls.OfType<Slider>().Single().Value = 80;
                controls.OfType<CheckBox>().Single().IsChecked = false;
                controls.OfType<Button>().Single(x => Equals(x.Content, "出发"))
                    .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                canvas.Refresh();
                await Task.Delay(130);
                bool HasLabel(string text) => canvas.GetVisualDescendants().OfType<TextBlock>().Any(x => x.Text == text);
                if (controls.OfType<ProgressBar>().Single().Value != 80 || !HasLabel("阿澄 · 森林 · 提示关闭") || !HasLabel("行进速度    80%"))
                    throw new Exception("Game UI input or model updates failed");
                CheckAlignment(window, "game-ui");
                using var bmp = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height));
                bmp.Render(window);
                bmp.Save(Path.Combine(dir, "game-ui.png"), new PngBitmapEncoderOptions());
                Select(1);
                await Task.Delay(100);
                var collect = canvas.GetVisualDescendants().OfType<Button>().Single(x => Equals(x.Content, "拾取"));
                for (int i = 0; i < 6; i++) collect.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                canvas.Refresh();
                if (!HasLabel("已收集全部水晶")) throw new Exception("Game UI score failed");
            }
            finally { window.Close(); }
        }
        await closed;
    }
}
