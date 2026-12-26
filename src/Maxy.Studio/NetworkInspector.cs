using Avalonia.Controls;
using Avalonia.Layout;
using Maxy.Runtime;

namespace Maxy.Studio;

sealed partial class Studio
{
    const string NetworkTitle = "网络同步";
    const string NetworkIcon = "M7 1H13V6H7Z M10 6V10 M4 14V10H16V14 M1 14H7V19H1Z M13 14H19V19H13Z";

    bool CanAddNetwork(Document scene, Node node) =>
        node.Network == null && project.Module.CanNetwork(scene, node);

    MenuItem AddNetworkCommand(Func<bool> current) =>
        NodeCommand(NetworkTitle, NetworkIcon, () =>
        {
            if (current()) EditSelection(n => n with { Network = new NetworkSettings() });
        });

    void NetworkInspector(Controls body, int[] indices, Func<bool> current, Action sync)
    {
        bool editing = view.Game == null;
        var nodes = indices.Select(i => view.Scene.Items[i]).ToArray();
        var settings = nodes.Select(n => n.Network!).ToArray();
        void Apply(Func<NetworkSettings, NetworkSettings> update)
        {
            if (editing && current()) EditSelection(n => n with { Network = update(n.Network!) });
        }
        void Toggle(string key, string name, string tip, Func<NetworkSettings, bool> read,
            Func<NetworkSettings, bool, NetworkSettings> write, bool enabled)
        {
            bool first = read(settings[0]);
            var toggle = new CheckBox
            {
                Tag = "Network." + key, MinWidth = 0, MinHeight = 0,
                IsEnabled = editing && enabled, IsChecked = settings.All(s => read(s) == first) ? first : null
            };
            CompactCheck(toggle, 16);
            toggle.HorizontalAlignment = HorizontalAlignment.Left;
            toggle.Click += (_, _) => Apply(s => write(s, toggle.IsChecked == true));
            ParameterRow(body, Label(name, Gray, 12), toggle, tip, "");
        }

        var owner = new ComboBox
        {
            Tag = "Network.OwnerNumber",
            ItemsSource = Enumerable.Range(1, 16).Select(i => $"玩家 {i}").Prepend("服务器").ToArray(),
            SelectedIndex = settings.All(s => s.OwnerNumber == settings[0].OwnerNumber) ? settings[0].OwnerNumber : -1,
            IsEnabled = editing, PlaceholderText = "—", MinHeight = 0, MinWidth = 0, Height = 22,
            HorizontalAlignment = HorizontalAlignment.Stretch, Padding = new(5, 0),
            VerticalContentAlignment = VerticalAlignment.Center, Background = Ink(Inset), BorderThickness = default
        };
        owner.SelectionChanged += (_, _) =>
        {
            if (owner.SelectedIndex is >= 0 and <= 16) Apply(s => s with { OwnerNumber = owner.SelectedIndex });
        };
        ParameterRow(body, Label("所有者", Gray, 12), owner, "选择服务器或玩家席位。客户端只能向自己拥有的可见对象发送请求，最终状态由服务器决定。", "");

        Toggle("SyncTransform", "同步变换", "同步位置、旋转和缩放。刚体必须同步变换。要完全取消同步，请移除此组件。",
            s => s.SyncTransform, (s, v) => s with { SyncTransform = v },
            settings.All(s => !s.SyncRigidbody && (s.SyncAnimator || !s.SyncTransform)));
        Toggle("SyncRigidbody", "同步刚体", "同步服务器的刚体姿态和速度。展厅使用包围盒碰撞体。仅限根对象，启用后自动同步变换。请先关闭同步动画。",
            s => s.SyncRigidbody, (s, v) => s with { SyncRigidbody = v, SyncTransform = true },
            nodes.All(n => !n.Parent.HasValue) && settings.All(s => !s.SyncAnimator));
        Toggle("SyncAnimator", "同步动画", "同步动画时间，展厅示例每 6 秒绕 Y 轴旋转一圈。请先关闭同步刚体。若只同步动画，需先勾选变换才能取消。",
            s => s.SyncAnimator, (s, v) => s with { SyncAnimator = v },
            settings.All(s => !s.SyncRigidbody && (s.SyncTransform || !s.SyncAnimator)));

        var rate = Label("同步频率", Gray, 12);
        var hz = SelectionNumber(indices, current, sync, n => n.Network!.SyncRate,
            (n, value) => n with { Network = n.Network! with { SyncRate = (int)MathF.Round(value) } },
            rate, "同步频率", step: 1, enabled: editing, min: 1, max: 20);
        hz.Tag = "Network.SyncRate";
        ParameterRow(body, rate, hz, "每秒同步次数，取整到 1 至 20。移动频繁的对象可用较高频率。", "Hz");

        var range = Label("可见范围", Gray, 12);
        var meters = SelectionNumber(indices, current, sync, n => n.Network!.VisibilityRange,
            (n, value) => n with { Network = n.Network! with { VisibilityRange = value } },
            range, "可见范围", step: .1f, enabled: editing, min: 0, max: 10000);
        meters.Tag = "Network.VisibilityRange";
        ParameterRow(body, range, meters, "0 表示全场可见。正值按水平距离限制服务器向附近玩家发送此对象，最大 10000 米。", "m");
    }
}
