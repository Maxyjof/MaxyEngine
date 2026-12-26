using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Maxy.Networking;

namespace Maxy.Studio;

sealed partial class Studio
{
    sealed class NetworkMonitor
    {
        const string Tx = "79D4AD", Rx = "8EBEFF";
        readonly TextBlock send = Label("发送 …", Tx, 13, true), receive = Label("接收 …", Rx, 13, true);
        readonly TextBlock tick = Label("", Gray, 12);
        readonly StackPanel rows = new();
        readonly Button pause, filter;
        readonly TextBox query = new()
        {
            PlaceholderText = "筛选组件、对象 ID 或消息", Width = 238, Height = 25, MinHeight = 0,
            FontSize = 12, VerticalContentAlignment = VerticalAlignment.Center, Padding = new(6, 0),
            Background = Ink(Inset), Foreground = Ink(White), BorderThickness = default
        };
        bool paused;
        int direction;
        public NetworkReport? Current { get; private set; }
        public StackPanel Panel { get; } = new() { Spacing = 6, IsVisible = false };

        static TextBlock Cell(string text, string color = White, bool number = false)
        {
            var cell = Label(text, color, 12);
            cell.TextTrimming = TextTrimming.CharacterEllipsis;
            if (number) cell.TextAlignment = TextAlignment.Right;
            return cell;
        }

        static Border Line(string color, string message, string component, string id,
            string count, string bytes, string rate, string background)
        {
            var row = Columns("102,*,78,56,75,72", Cell(message, color), Cell(component),
                Cell(id, Gray), Cell(count, Gray, true), Cell(bytes, White, true), Cell(rate, color, true));
            var line = Box(row, background, 0);
            line.Padding = new(8, 0, 20, 0);
            line.Height = 23;
            return line;
        }

        public NetworkMonitor()
        {
            pause = Btn("暂停显示", TogglePause);
            filter = Btn("全部方向", CycleFilter);
            Describe(pause, "冻结当前面板，服务器继续采样。");
            Describe(filter, "依次切换服务器发送、接收和全部方向。");
            Describe(query, "输入消息名、组件名或对象 ID 的部分字符。");
            query.TextChanged += (_, _) => Refresh();
            Panel.Children.Add(Columns("*,*,Auto", send, receive, tick));
            var actions = Row(6);
            actions.Children.Add(query);
            actions.Children.Add(filter);
            actions.Children.Add(pause);
            Panel.Children.Add(Columns("*,Auto", Label("网络分析", White, 13, true), actions));
            Panel.Children.Add(Line(Gray, "消息", "组件", "对象 ID", "次数", "累计 B", "B/s", "414141"));
            Panel.Children.Add(new ScrollViewer { Height = 230, Content = rows });
            Panel.Children.Add(Label("上方为传输层速率。表格按应用层累计字节排序，快照包头单列。", Gray, 12));
        }

        void TogglePause()
        {
            paused = !paused;
            pause.Content = paused ? "继续显示" : "暂停显示";
        }

        void CycleFilter()
        {
            direction = (direction + 1) % 3;
            filter.Content = direction switch { 1 => "仅看发送", 2 => "仅看接收", _ => "全部方向" };
            Refresh();
        }

        public void Reset()
        {
            if (paused) TogglePause();
            direction = 2;
            Current = null;
            CycleFilter();
            query.Text = "";
            send.Text = "发送 …";
            receive.Text = "接收 …";
            tick.Text = "";
            rows.Children.Clear();
        }

        public void Update(LocalPlaytest run)
        {
            if (paused || run.ReadProfile() is not { } frame || Current?.Tick == frame.Tick) return;
            Current = frame;
            send.Text = $"↑  发送   {frame.WireSentPerSecond / 1024:F2} KiB/s";
            receive.Text = $"↓  接收   {frame.WireReceivedPerSecond / 1024:F2} KiB/s";
            tick.Text = $"Tick {frame.Tick}    ·    {frame.Seconds * 1000:F0} ms";
            Refresh();
        }

        void Refresh()
        {
            if (Current == null) return;
            string keyword = query.Text?.Trim() ?? "";
            rows.Children.Clear();
            foreach (var item in Current.Rows.OrderByDescending(s => s.Bytes))
            {
                if (direction == 1 && !item.Outbound || direction == 2 && item.Outbound) continue;
                string detail = $"{item.Message}   {item.Component}   {(item.ObjectId == Guid.Empty ? "" : item.ObjectId.ToString())}";
                if (!detail.Contains(keyword, StringComparison.OrdinalIgnoreCase)) continue;
                var line = Line(item.Outbound ? Tx : Rx, (item.Outbound ? "↑  " : "↓  ") + item.Message,
                    item.Component != "" ? item.Component : item.Message == "Snapshot" ? "快照头" : "会话",
                    item.ObjectId == Guid.Empty ? "—" : item.ObjectId.ToString("N")[..8],
                    item.Count.ToString(), item.Bytes.ToString(), item.BytesPerSecond.ToString("F0"),
                    rows.Children.Count % 2 == 0 ? "303030" : "353535");
                Describe(line, detail.Trim() + $"    {item.Bytes} B");
                rows.Children.Add(line);
                if (rows.Children.Count == 100)
                {
                    rows.Children.Add(Label("仅显示前 100 项，可使用筛选框缩小范围。", Gray, 12));
                    break;
                }
            }
            if (rows.Children.Count == 0) rows.Children.Add(Label("暂无匹配流量", Gray, 12));
        }
    }
}
