using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Maxy.Debugging;

namespace Maxy.Studio;

sealed partial class Studio
{
    LivePanel? remote;

    void OpenLiveStudio()
    {
        if (remote != null)
        {
            if (remote.Window.WindowState == WindowState.Minimized) remote.Window.WindowState = WindowState.Normal;
            remote.Window.Activate();
            return;
        }
        remote = new LivePanel(this);
        remote.Window.Closed += (_, _) => remote = null;
        remote.Window.Show(this);
    }

    sealed partial class LivePanel
    {
        public Window Window { get; }
        readonly TextBox address = Input("http://127.0.0.1:8731"), secret = Input("F8 查看临时令牌");
        readonly TextBox search = Input("搜索对象或组件"), filter = Input("筛选日志");
        readonly TextBlock status = Label("", Gray, 12), title = Label("等待连接", Mint, 12, true);
        readonly TextBlock selection = Label("检查器", White, 12, true), total = Label("0", Gray, 12);
        readonly TextBlock fps = Label("—", "79D5B3", 22), ms = Label("—", White, 22), frame = Label("—", White, 22);
        readonly StackPanel items = new(), fields = new(), logs = new();
        readonly ScrollViewer scroll = new();
        readonly Button connect, pause;
        readonly LivePlot plot = new();
        readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
        PlayerDebugClient? client;
        CancellationTokenSource? stop;
        DebugState? current;
        Guid selected;
        (Guid Id, string Name, bool Active)[] displayed = [];
        DebugLog[] recent = [];
        bool writing, polling;

        static TextBox Input(string hint) => new()
        {
            PlaceholderText = hint, MinWidth = 0, MinHeight = 0, Height = 24, Padding = new(6, 0),
            VerticalContentAlignment = VerticalAlignment.Center, Background = Ink(Inset), FontSize = 12,
            BorderThickness = default, Foreground = Ink(White)
        };

        static Control Pane(string icon, Control header, Control content)
        {
            var body = new Grid { RowDefinitions = new("34,*") };
            var caption = Columns("23,*", VectorIcon(icon, Mint, 14), header);
            Put(body, Box(caption, "303135", 5), 0);
            Put(body, Box(content, "27282B", 0), 0, 1);
            return body;
        }

        public LivePanel(Studio owner)
        {
            Window = new Window
            {
                Title = "运行时检查器  ·  Maxy Studio", Icon = owner.Icon, FontFamily = owner.FontFamily,
                Width = 1056, Height = 638, MinWidth = 910, MinHeight = 520,
                Background = Ink(Dark), WindowStartupLocation = WindowStartupLocation.CenterOwner
            };
            address.Text = PlayerDebugClient.DefaultEndpoint;
            secret.IsUndoEnabled = false;
            secret.PasswordChar = '●';
            Describe(address, "输入播放器 F8 显示的 HTTP 地址。私网连接仅用于可信隔离网络。");
            Describe(secret, "令牌仅在本次连接中使用，断开后需要重新输入。");
            connect = Btn("连接", () => { if (client == null) _ = Connect(); else Disconnect(); }, true);
            pause = Btn("暂停游戏", () => _ = Change((c,t) => c.PauseAsync(current?.Paused != true, t)));
            pause.IsEnabled = false;
            Describe(pause, "暂停或恢复目标播放器。联机模式下只允许读取。");
            secret.KeyDown += (_, e) => { if (e.Key == Key.Enter && client == null) _ = Connect(); };
            var tools = Columns("Auto,2*,Auto,*,72,90", Caption(GameIcon, "播放器"), address, Label("令牌", Gray, 12), secret, connect, pause);
            tools.ColumnSpacing = 8;
            var left = new Grid { RowDefinitions = new("38,*") };
            Put(left, Box(search, "27282B", 7), 0);
            Put(left, new ScrollViewer { Content = items }, 0, 1);
            search.TextChanged += (_, _) => Objects();

            static Control Metric(string label, TextBlock value) =>
                new StackPanel { Spacing = 3, Children = { Label(label, Gray, 11), value } };
            var stats = new Grid { RowDefinitions = new("68,*,26") };
            Put(stats, Box(Columns("*,*,*", Metric("帧率   FPS", fps), Metric("帧间隔   ms", ms), Metric("帧序号", frame)), "27282B", 10), 0);
            Put(stats, plot, 0, 1);
            Put(stats, Box(Label("最近 120 次采样   ·   显示循环帧率", Gray, 11), "27282B", 5), 0, 2);
            var mid = new Grid { RowDefinitions = new("*,2,*") };
            Put(mid, Pane(GraphIcon, Columns("*,Auto", Label("性能监视", White, 12, true), Label("500 ms", Gray, 11)), stats), 0);
            filter.Width = 152;
            filter.TextChanged += (_, _) => Logs(true);
            scroll.Content = logs;
            Put(mid, Pane(CodeIcon, Columns("*,Auto", Label("控制台", White, 12, true), filter), scroll), 0, 2);

            selection.TextTrimming = title.TextTrimming = status.TextTrimming = TextTrimming.CharacterEllipsis;
            var sections = Columns("22*,43*,35*",
                Pane(StackIcon, Columns("*,Auto", Label("场景对象", White, 12, true), total), left), mid,
                Pane(GearIcon, selection, new ScrollViewer { Content = fields }));
            sections.ColumnSpacing = 2;
            var body = new Grid { RowDefinitions = new("46,*,31") };
            Put(body, Box(tools, PanelColor, 8), 0);
            Put(body, sections, 0, 1);
            Put(body, Box(Columns("36*,64*", title, status), "303135", 7), 0, 2);
            Window.Content = body;
            Window.Closed += (_, _) => Disconnect();
            timer.Tick += (_, _) => _ = Poll();
            Notice("启动支持网页调试的 Player，按 F8 获取地址和令牌。HTTP 仅限可信开发网络。");
        }

        void Notice(string message, bool error = false)
        {
            status.Text = message;
            ToolTip.SetTip(status, message);
            status.Foreground = Ink(error ? "FFAE8B" : Gray);
        }

        async Task Connect()
        {
            try
            {
                client = new PlayerDebugClient(address.Text?.Trim() ?? "", secret.Text?.Trim() ?? "");
                stop = new();
                secret.Clear();
                secret.PlaceholderText = "已使用临时令牌";
                address.IsEnabled = secret.IsEnabled = false;
                connect.Content = "断开";
                title.Text = "正在连接…";
                timer.Start();
                await Poll();
            }
            catch (Exception ex) { Disconnect(ex.Message); }
        }

        void Disconnect(string? error = null)
        {
            timer.Stop();
            stop?.Cancel();
            stop?.Dispose();
            client?.Dispose();
            client = null;
            stop = null;
            writing = polling = false;
            current = null;
            address.IsEnabled = secret.IsEnabled = true;
            pause.IsEnabled = false;
            pause.Content = "暂停游戏";
            secret.PlaceholderText = "F8 查看临时令牌";
            connect.Content = "连接";
            selected = Guid.Empty;
            title.Text = "未连接";
            selection.Text = "检查器";
            total.Text = "0";
            frame.Text = ms.Text = fps.Text = "—";
            recent = [];
            displayed = [];
            inspected = Guid.Empty;
            controls.Clear();
            fields.Children.Clear();
            items.Children.Clear();
            logs.Children.Clear();
            plot.Reset();
            Notice(error ?? "已断开。播放器继续保持当前状态。", error != null);
        }

        async Task Poll()
        {
            if (client is not { } connection || polling || writing) return;
            polling = true;
            try
            {
                var next = await connection.StateAsync(stop!.Token);
                if (connection != client || writing) return;
                if (current == null) Notice(next.CanPause ? "修改仅作用于本次运行。数值支持表达式，按 Enter 或移开焦点提交。" : "此会话只支持查看运行状态。");
                current = next;
                title.Text = $"{next.Project}    /    {next.Scene}    ·    {(next.Paused ? "已暂停" : "已连接")}";
                frame.Text = next.Frame.ToString();
                fps.Text = next.Fps.ToString("F1");
                ms.Text = next.FrameMs.ToString("F2");
                pause.IsEnabled = next.CanPause;
                pause.Content = next.Paused ? "继续游戏" : "暂停游戏";
                plot.Push(next.Fps);
                Objects();
                Logs(false);
            }
            catch (Exception ex) { if (connection == client) Disconnect(ex.Message); }
            finally { if (connection == client) polling = false; }
        }

        async Task Change(Func<PlayerDebugClient,CancellationToken,Task> apply)
        {
            if (client is not { } connection || current == null) return;
            if (writing) { Notice("上次操作仍在等待响应，本次更改未发送。", true); return; }
            writing = true;
            pause.IsEnabled = false;
            try
            {
                await apply(connection, stop!.Token);
                if (connection == client) Notice("播放器已确认更改。仅本次运行有效。");
            }
            catch (Exception ex) { if (connection == client) Notice(ex.Message, true); }
            finally
            {
                if (connection == client)
                {
                    writing = false;
                    await Poll();
                }
            }
        }

        void Objects()
        {
            if (current == null) return;
            string query = search.Text?.Trim() ?? "";
            bool Match(string text) => text.Contains(query, StringComparison.OrdinalIgnoreCase);
            var next = current.Objects.Where(o => Match(o.Name) || o.Components.Any(c => Match(c.Name)))
                .Select(o => (o.Id, o.Name, o.Active)).ToArray();
            total.Text = $"{next.Length} / {current.Objects.Length}";
            if (!next.SequenceEqual(displayed))
            {
                displayed = next;
                if (!next.Any(o => o.Id == selected)) selected = next.FirstOrDefault().Id;
                items.Children.Clear();
                foreach (var obj in displayed)
                {
                    var b = Btn("", () => { selected = obj.Id; Inspect(); });
                    b.Content = Caption(StackIcon, obj.Name, obj.Active ? White : "96999D", 12);
                    b.HorizontalAlignment = HorizontalAlignment.Stretch;
                    b.HorizontalContentAlignment = HorizontalAlignment.Left;
                    b.Height = 26;
                    b.Padding = new(10, 1);
                    b.Focusable = true;
                    b.Tag = obj.Id;
                    Describe(b, obj.Name + "  ·  " + obj.Id);
                    b.Background = Ink(selected == obj.Id ? Blue : "27282B");
                    items.Children.Add(b);
                }
            }
            Inspect();
        }

        void Logs(bool force)
        {
            if (current == null || !force && recent.SequenceEqual(current.Logs)) return;
            recent = current.Logs;
            logs.Children.Clear();
            foreach (var entry in recent)
            {
                if (!entry.Message.Contains(filter.Text ?? "", StringComparison.OrdinalIgnoreCase)) continue;
                string color = entry.Level switch { "warning" => "FFCA73", "error" => "FF9389", _ => "A0CAFF" };
                var text = Label(entry.Message, White, 12);
                text.TextWrapping = TextWrapping.Wrap;
                logs.Children.Add(Box(Columns("96,*", Label(entry.Time, color, 11), text),
                    logs.Children.Count % 2 == 0 ? "303135" : "2A2B2E", 6));
            }
            scroll.ScrollToEnd();
        }
    }
}
