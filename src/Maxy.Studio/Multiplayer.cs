using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace Maxy.Studio;

sealed partial class Studio
{
    const string PlayersIcon = "M10 6 A3.5 3.5 0 1 1 3 6 A3.5 3.5 0 1 1 10 6 M1 18 V16 Q1 12 6.5 12 Q12 12 12 16 V18 M13 3 A3.5 3.5 0 0 1 13 10 M14 12 Q19 12 19 16 V18";
    PlaytestOptions lastPlaytest = new("Playroom", 2, 0, 0, false);

    async void Multiplayer()
    {
        try { await MultiplayerDialog(null); }
        catch (Exception e) { Log(e.GetBaseException().Message, LogLevel.Error, e.ToString()); }
    }

    async Task MultiplayerDialog(string? verify)
    {
        CommitInspectorEdit();
        var dialog = new Window
        {
            FontFamily = FontFamily, Icon = Icon, Title = "多人试玩  /  " + project.Name,
            Background = Ink(PanelColor), Width = 472, Height = 478,
            CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false
        };
        var body = new StackPanel { Spacing = 8, Margin = new(16, 12) };
        static TextBox Field() => new()
        {
            MinHeight = 0, Height = 24, MinWidth = 0, FontSize = 12,
            Background = Ink(Inset), Foreground = Ink(White), Padding = new(6, 0),
            BorderThickness = default, CornerRadius = new(1), VerticalContentAlignment = VerticalAlignment.Center
        };
        var header = Caption(PlayersIcon, "多人试玩", White, 17);
        body.Children.Add(Columns("*,Auto", header, Label("本机独立服务器   /   UDP", Mint, 12)));
        var hint = Label("切换玩家窗口后，用 WASD 移动，按 E 拾取金币。", Gray, 12);
        body.Children.Add(hint);
        var fields = new StackPanel { Spacing = 8 };
        body.Children.Add(fields);
        var monitor = new NetworkMonitor();
        body.Children.Add(monitor.Panel);
        var initialSize = new Size(dialog.Width, dialog.Height);
        void ShowMonitor(bool active)
        {
            fields.IsVisible = !active;
            monitor.Panel.IsVisible = active;
            dialog.Width = active ? 640 : initialSize.Width;
            dialog.Height = active ? 524 : initialSize.Height;
            if (active) monitor.Reset();
        }
        var room = Field();
        room.Text = lastPlaytest.Room;
        room.MaxLength = 24;
        fields.Children.Add(SettingRow("114,*", "房间名称", "1 到 24 个字符，允许中文、字母、数字、下划线和短横线。仅限本机连接。", room));
        DraftNumber Number(string name, string help, string unit, int min, int max, int initial)
        {
            var input = Field();
            var value = new DraftNumber(input);
            value.Reset(initial);
            fields.Children.Add(NumberSetting(name, help, input, unit, 1, min, max, 114));
            return value;
        }
        var players = Number("玩家数量", "每位玩家启动一个播放器进程。建议先用两个窗口测试。", "人", 1, 16, lastPlaytest.Players);
        var relay = new CheckBox
        {
            Content = "通过本机中继连接", FontSize = 12, MinHeight = 24,
            IsChecked = verify == null ? lastPlaytest.Relay : Program.Args.Contains("--relay")
        };
        fields.Children.Add(SettingRow("114,*", "连接方式", "额外启动一个本机 UDP 中继。关闭时，玩家直接连接本机服务器。", relay));
        var maps = Field();
        maps.Text = lastPlaytest.Maps;
        maps.MaxLength = 256;
        maps.PlaceholderText = "当前场景 · 可填 Main,Garden";
        fields.Children.Add(SettingRow("114,*", "场景轮换", "填写项目根目录下的 .scene 文件名，省略扩展名，用逗号分隔。留空使用当前场景。", maps));
        var seconds = Number("轮换间隔", "填写多个场景时按服务器模拟时间自动切换。", "s", 2, 3600, lastPlaytest.Seconds);
        var web = new CheckBox { Content = "允许本机浏览器只读检查", FontSize = 12, MinHeight = 24 };
        fields.Children.Add(SettingRow("114,*", "网页调试", "仅本次试玩。各窗口从端口 8731 起按顺序分配，在玩家窗口按 F8 查看地址和临时令牌。", web));
        fields.Children.Add(Box(Label("网络模拟", White, 12, true), "404040", 6));
        var latency = Number("单程延迟", "每个方向模拟的网络延迟，往返时间约为该值的两倍。", "ms", 0, 500, lastPlaytest.Latency);
        var loss = Number("模拟丢包率", "仅随机丢弃移动输入和状态快照，可靠事件保留。设为 0 可关闭丢包模拟。", "%", 0, 30, lastPlaytest.Loss);

        var info = Label("", Gray, 12);
        info.TextWrapping = TextWrapping.Wrap;
        var action = Btn("", () => { }, true);
        action.Width = 108;
        var close = Btn("关闭", dialog.Close);
        Describe(close, "关闭时同时结束本次启动的所有玩家和服务器。");
        var buttons = Row(6);
        buttons.Children.Add(close);
        buttons.Children.Add(action);
        var footer = Box(Columns("*,Auto", info, buttons), "303030", 12);
        var layout = new Grid { RowDefinitions = new("*,Auto") };
        Put(layout, body, 0);
        Put(layout, footer, 0, 1);
        dialog.Content = layout;
        var state = Label("", Gray, 12);
        state.TextWrapping = TextWrapping.Wrap;
        body.Children.Add(state);

        LocalPlaytest? run = null;
        bool connected = false;
        var watcher = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        PlaytestOptions? Read()
        {
            var name = room.Text?.Trim() ?? "";
            if (name.Length is < 1 or > 24 || name.StartsWith("--", StringComparison.Ordinal) || name.Any(c => !char.IsLetterOrDigit(c) && c is not ('_' or '-')) ||
                !players.TryInt(out var count) || count is < 1 or > 16 ||
                !latency.TryInt(out var ms) || ms is < 0 or > 500 ||
                !loss.TryInt(out var percent) || percent is < 0 or > 30) return null;
            if (!seconds.TryInt(out var interval) || interval is < 2 or > 3600) return null;
            string rotation = maps.Text?.Trim().Replace('，', ',') ?? "";
            if (rotation.Length != 0 && rotation.Split(',', StringSplitOptions.TrimEntries).Any(s => !Networking.MapOffer.ValidName(s)))
                return null;
            return new(name, count, ms, percent, relay.IsChecked == true, rotation, interval, web.IsChecked == true);
        }
        void RefreshForm()
        {
            fields.IsEnabled = run == null;
            var issue = project.ModuleName != "Sandbox" ? "请打开 Sandbox 或使用该模板创建的项目。" :
                view.Game != null ? "请先停止单机试玩。" :
                compiling || scriptsPending ? "等待脚本编译…" :
                failed ? "请先修复脚本编译错误。" :
                Read() == null ? "请检查房间名称及参数范围。" : null;
            action.IsEnabled = run != null || issue == null;
            action.Content = run != null ? "停止试玩" : saved != EditableScene ? "保存并启动" : "启动试玩";
            action.Background = Ink(run == null ? Blue : "874340");
            info.Text = run == null ? issue ?? "仅连接本机  ·  自动分配端口" :
                run.Port == 0 ? "正在分配端口…" : $"127.0.0.1  :  {run.Port}";
            info.Foreground = Ink(run == null && issue != null ? "FFCE88" : Gray);
        }
        void Message(string text, bool error = false)
        {
            state.Text = text;
            state.Foreground = Ink(error ? "FFAA95" : Mint);
        }
        void Stop()
        {
            if (run == null) return;
            var session = run;
            run = null;
            connected = false;
            ShowMonitor(false);
            session.Dispose();
            Message("已停止，服务器与玩家进程均已退出。");
            Log("多人试玩已停止");
            RefreshForm();
        }
        async Task Start()
        {
            RefreshForm();
            if (!action.IsEnabled || run != null || Read() is not { } options) throw new InvalidOperationException(info.Text);
            if (saved != EditableScene && !Save()) throw new InvalidOperationException("场景保存失败，请检查控制台。");
            if (options.Maps.Length > 0)
                foreach (string map in options.Maps.Split(',', StringSplitOptions.TrimEntries))
                    Runtime.ProjectMap.Load(project, map);
            lastPlaytest = options with { Web = false };
            var current = run = new LocalPlaytest();
            Message("正在启动服务器并等待各个玩家的首个快照…");
            RefreshForm();
            try
            {
                await current.Start(project.Root, options, verify);
                if (run != current) return;
                Message(options.Web ? "网页调试已开启。在玩家窗口按 F8 查看地址和令牌。" : $"已连接 {options.Players} 位玩家。关闭此窗口将结束本次试玩。");
                Log($"多人试玩已连接   ·   {options.Room}   ·   {options.Players} 人   ·   UDP {current.Port}");
                RefreshForm();
                connected = true;
                ShowMonitor(true);
                monitor.Update(current);
            }
            catch when (run != current) { }
            catch { Stop(); throw; }
        }
        void Failure(Exception e)
        {
            Message(e.GetBaseException().Message, true);
            Log("多人试玩   ·   " + e.GetBaseException().Message, LogLevel.Error, e.ToString());
            RefreshForm();
        }
        watcher.Tick += (_, _) =>
        {
            RefreshForm();
            if (!connected || run == null) return;
            try
            {
                monitor.Update(run);
                if (verify != null) return;
                if (!run.ServerRunning)
                {
                    Stop();
                    throw new InvalidOperationException("本机服务器或中继提前退出，已停止试玩。");
                }
                if (run.Connected == 0) Stop();
                else if (run.Connected < lastPlaytest.Players)
                    Message($"剩余 {run.Connected} 位玩家。停止后重新启动可恢复全部窗口。");
            }
            catch (Exception e) { Failure(e); }
        };
        action.Click += async (_, _) =>
        {
            try { if (run != null) Stop(); else await Start(); }
            catch (Exception e) { Failure(e); }
        };
        dialog.KeyDown += (_, e) => { if (e.Key == Key.Escape && !e.Handled) dialog.Close(); };
        dialog.Closed += (_, _) =>
        {
            watcher.Stop();
            try { Stop(); } catch (Exception e) { Failure(e); }
        };
        Message("使用项目场景和访客模型，支持抢金币与自定义联机脚本。");
        RefreshForm();
        watcher.Start();
        var closed = dialog.ShowDialog(this);
        if (verify != null)
        {
            void Capture(string name)
            {
                CheckAlignment(dialog, name);
                using var image = new RenderTargetBitmap(new PixelSize((int)dialog.Bounds.Width, (int)dialog.Bounds.Height));
                image.Render(dialog);
                image.Save(Path.Combine(verify, name + ".png"), new PngBitmapEncoderOptions());
            }
            try
            {
                await Task.Delay(200);
                for (int i = 0; i < 200 && (compiling || scriptsPending); i++) await Task.Delay(50);
                await VerifySettingNumbers(dialog, 4);
                seconds.Reset(30);
                room.Text = "bad room";
                RefreshForm();
                if (action.IsEnabled) throw new Exception("非法房间名未被拦截。");
                room.Text = "Maxy-双人";
                latency.Reset(40);
                loss.Reset(3);
                await Task.Delay(400);
                Capture("network-settings");
                await Start();
                var current = run ?? throw new Exception("联机启动中断。");
                await Task.Delay(150);
                Capture("network-running");
                // The profiler publishes independently of the first rendered client frame.
                Networking.NetworkReport? report = null;
                for (int attempt = 0; attempt < 100 && current.ServerRunning; attempt++)
                {
                    await Task.Delay(100);
                    monitor.Update(current);
                    if (monitor.Current is { WireSent: > 0, WireReceived: > 0 } frame &&
                        frame.Rows.Any(r => r.Outbound && r.Message == "Snapshot" && r.ObjectId != Guid.Empty && r.Bytes > 0) &&
                        frame.Rows.Any(r => !r.Outbound && r.Message == "Move" && r.ObjectId != Guid.Empty && r.Bytes > 0))
                    {
                        report = frame;
                        break;
                    }
                }
                if (report == null) throw new Exception($"未采集到双向网络对象流量。最后报告步数 {monitor.Current?.Tick}");
                watcher.Stop();
                File.WriteAllBytes(Path.Combine(verify, "network-profiler.json"),
                    System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(report, Networking.NetworkReportJson.Default.NetworkReport));
                await Task.Delay(60);
                Capture("network-profiler");
                await current.CheckReports(verify, lastPlaytest);
                Stop();
                if (!current.Stopped || !action.IsEnabled) throw new Exception("联机进程未释放。");
                await Task.Delay(150);
                Capture("network-stopped");
            }
            finally { dialog.Close(); }
        }
        await closed;
    }
}
