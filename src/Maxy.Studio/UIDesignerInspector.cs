using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Maxy.Runtime;

namespace Maxy.Studio;

sealed partial class Studio
{
    static Control BuildUIInspector(UiNode node, Node[] objects, Action pickImage, Action<UiNode> change)
    {
        var root = new Grid { RowDefinitions = new("*,Auto") };
        var content = new StackPanel();
        var notice = Label("", "FFBF85", 12);
        notice.TextWrapping = TextWrapping.Wrap;
        notice.Margin = new(12, 8);
        notice.IsVisible = false;
        Put(root, new ScrollViewer { Content = content, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }, 0);
        Put(root, notice, 0, 1);

        var fields = new StackPanel();
        void Section(string title)
        {
            var bar = Box(Label(title, White, 12, true), "414245", 0);
            bar.Padding = new(12, 6);
            bar.BorderThickness = new(0, 0, 0, 1);
            bar.BorderBrush = Ink(Inset);
            content.Children.Add(bar);
            fields = new StackPanel { Margin = new(12, 8, 14, 10), Spacing = 4 };
            content.Children.Add(fields);
        }

        TextBlock Add(string title, string tip, Control field)
        {
            var caption = Label(title, Gray, 12);
            Help(caption, title, tip);
            Help(field, title, tip);
            AutomationProperties.SetName(field, title);
            fields.Children.Add(Columns("68,*", caption, field));
            return caption;
        }

        // Retain the controls and their focus while updating the immutable node.
        bool Apply(Func<UiNode> next)
        {
            notice.IsVisible = false;
            try
            {
                var updated = next();
                if (updated != node)
                {
                    change(updated);
                    node = updated;
                }
                return true;
            }
            catch (InvalidDataException e)
            {
                notice.Text = e.Message;
                notice.IsVisible = true;
                return false;
            }
        }

        void Toggle(string title, string tip, bool value, Func<bool, UiNode> set)
        {
            var box = new CheckBox { IsChecked = value, MinHeight = 0, Height = 24, Padding = default };
            box.IsCheckedChanged += (_, _) =>
            {
                bool selected = box.IsChecked == true;
                if (selected == value) return;
                if (Apply(() => set(selected))) value = selected;
                else box.IsChecked = value;
            };
            Add(title, tip, box);
        }

        void TextField(string title, string tip, Func<string> read, Func<string, UiNode> set,
            bool multiline = false, bool color = false, bool number = false, string placeholder = "", bool integer = false)
        {
            var input = new TextBox
            {
                Text = read(), PlaceholderText = placeholder, Background = Ink(Inset), MinWidth = 0,
                Height = multiline ? 88 : 24, MinHeight = 0, AcceptsReturn = multiline, FontSize = 12,
                VerticalContentAlignment = multiline ? VerticalAlignment.Top : VerticalAlignment.Center,
                Padding = new(6, multiline ? 4 : 0), BorderThickness = default, CornerRadius = new(2)
            };
            void Commit()
            {
                var text = input.Text ?? "";
                if (text == read()) return;
                Apply(() => set(text));
                input.Text = read();
            }
            input.LostFocus += (_, _) => Commit();
            input.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape) input.Text = read();
                else if (e.Key == Key.Enter && (!multiline || e.KeyModifiers.HasFlag(KeyModifiers.Control))) Commit();
                else return;
                input.SelectAll();
                e.Handled = true;
            };

            if (color)
            {
                var swatch = new Border { BorderThickness = new(1), BorderBrush = Ink(Dark), CornerRadius = new(2), Height = 23 };
                void Preview()
                {
                    swatch.Background = Color.TryParse(input.Text ?? "", out var tint) ? new SolidColorBrush(tint) : Brushes.Transparent;
                }
                input.TextChanged += (_, _) => Preview();
                Preview();
                var picker = Btn("", () => { });
                picker.Focusable = true;
                picker.Content = swatch;
                picker.Padding = default;
                picker.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                picker.HorizontalAlignment = HorizontalAlignment.Stretch;
                picker.Background = Ink(Inset);
                picker.Height = 24;
                Help(picker, "选择预设颜色", "点击选择常用颜色，也可以在右侧直接输入十六进制色值。");
                picker.Click += (_, _) =>
                {
                    var menu = new ContextMenu();
                    foreach (var (name, hex) in new[]
                    {
                        ("白色", "#FFFFFF"), ("浅灰", "#BFC4CC"), ("深灰", "#242830"),
                        ("蓝色", "#8EBEFA"), ("薄荷绿", "#69C9B2"), ("金色", "#FFBE38"),
                        ("珊瑚红", "#FF756F"), ("半透明深灰", "#DF20242C"), ("透明", "#00000000")
                    })
                    {
                        var chip = new Border { Width = 14, Height = 14, Background = Brush.Parse(hex),
                            BorderBrush = Ink("62666C"), BorderThickness = new(1), CornerRadius = new(2) };
                        var item = new MenuItem { Header = Columns("20,6,92", chip, new Border(), Label(name, White, 12)) };
                        item.Click += (_, _) => { input.Text = hex; Commit(); };
                        menu.Items.Add(item);
                    }
                    menu.Open(picker);
                };
                Add(title, tip, Columns("27,4,*", picker, new Border(), input));
                Help(input, title, tip);
                AutomationProperties.SetName(input, title);
                return;
            }

            if (number) ToolTip.SetTip(input, NumericExpression.Hint);
            var caption = Add(title, tip, input);
            if (!number) return;
            double origin = 0;
            Scrub(caption, input, integer ? 1f : .25f,
                () => double.TryParse(read(), NumberStyles.Float, CultureInfo.InvariantCulture, out origin),
                delta => input.Text = (origin + delta).ToString(integer ? "0" : "0.###", CultureInfo.InvariantCulture),
                cancel => { if (cancel) input.Text = read(); else Commit(); }, title);
            Help(caption, title, tip);
        }

        void Number(string title, string tip, Func<double?> read, Func<double, UiNode> set, Func<UiNode>? auto = null)
        {
            TextField(title, tip, () => read()?.ToString("R", CultureInfo.InvariantCulture) ?? "", text =>
            {
                if (auto != null && string.IsNullOrWhiteSpace(text)) return auto();
                if (!NumericExpression.TryDouble(text, read() ?? 0, out var value))
                    throw new InvalidDataException(NumericExpression.Error);
                return set(value);
            }, number: true, placeholder: auto == null ? "" : "自动");
        }

        void Choice(string title, string tip, string[] labels, int index, Func<int, UiNode> choose)
        {
            var box = new ComboBox
            {
                ItemsSource = labels, SelectedIndex = index, MinWidth = 0, MinHeight = 0,
                FontSize = 12, Height = 24, Padding = new(6, 0), Background = Ink(Inset),
                HorizontalAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center
            };
            box.SelectionChanged += (_, _) =>
            {
                int selected = box.SelectedIndex;
                if (selected < 0 || selected == index) return;
                if (Apply(() => choose(selected))) index = selected;
                else box.SelectedIndex = index;
            };
            Add(title, tip, box);
        }

        void Placement()
        {
            Choice("显示方式", "屏幕固定使用九点锚定。世界跟随将面板底部中心对齐到对象的投影位置，保持屏幕尺寸。",
                ["屏幕固定", "世界跟随"], node.WorldTarget == null ? 0 : 1, i =>
                {
                    if (i == 0) return node with { WorldTarget = null, WorldHeight = 0 };
                    if (objects.Length == 0) throw new InvalidDataException("请先返回场景，添加一个跟随对象。");
                    return node with { WorldTarget = objects[0].Id, WorldHeight = 1.5 };
                });

            if (node.WorldTarget is not Guid target)
            {
                Anchors();
                return;
            }

            var duplicateNames = objects.GroupBy(o => o.Name).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
            var labels = objects.Select(o => duplicateNames.Contains(o.Name)
                ? $"{o.Name} · {o.Id.ToString("N")[..8]}" : o.Name).ToList();
            var index = Array.FindIndex(objects, o => o.Id == target);
            bool missing = index < 0;
            if (missing)
            {
                index = labels.Count;
                labels.Add($"已丢失 · {target.ToString("N")[..8]}");
            }
            Choice("跟随对象", $"按对象 ID 绑定，重命名不影响跟随。{target}", labels.ToArray(), index,
                i => node with { WorldTarget = objects[i].Id });
            var hint = Label(missing ? "目标已丢失，试玩时将隐藏此面板。请重新选择对象。"
                : "画布中心代表目标位置。按 F5 查看实际跟随效果。", missing ? "FFBF85" : Gray, 12);
            hint.TextWrapping = TextWrapping.Wrap;
            fields.Children.Add(hint);
            Number("局部高度", "沿对象局部 Y 轴的偏移，受旋转和缩放影响。单位为场景单位，范围 ±10000。",
                () => node.WorldHeight, v => node with { WorldHeight = v });
        }

        void Anchors()
        {
            string[] names = ["左上", "上方居中", "右上", "左侧居中", "居中", "右侧居中", "左下", "下方居中", "右下"];
            var matrix = new Grid { ColumnDefinitions = new("22,22,22"), RowDefinitions = new("20,20,20") };
            var current = Label(names[(int)node.Anchor], White, 12);
            void Paint()
            {
                current.Text = names[(int)node.Anchor];
                foreach (var button in matrix.Children.Cast<Button>())
                    button.Background = Ink((GameUI.Anchor)button.Tag! == node.Anchor ? Blue : Inset);
            }
            foreach (var anchor in Enum.GetValues<GameUI.Anchor>())
            {
                int i = (int)anchor;
                var button = Btn("", () =>
                {
                    if (Apply(() => node with { Anchor = anchor })) Paint();
                });
                button.Tag = anchor;
                button.Focusable = true;
                button.Content = new Border { Width = 5, Height = 5, CornerRadius = new(1), Background = Ink(White) };
                button.Margin = new(1);
                button.MinWidth = button.MinHeight = 0;
                button.HorizontalAlignment = HorizontalAlignment.Stretch;
                button.VerticalAlignment = VerticalAlignment.Stretch;
                button.Padding = default;
                Help(button, names[i], "切换面板相对于游戏画面的对齐位置，保留偏移。");
                AutomationProperties.SetName(button, names[i]);
                Put(matrix, button, i % 3, i / 3);
            }
            Paint();
            Add("锚点", "改变画面比例时，面板会保持相对所选位置的偏移。", Columns("66,9,*", matrix, new Border(), current));
        }

        Section(node.Kind switch
        {
            UiKind.Panel => "面板", UiKind.Row => "水平布局", UiKind.Column => "垂直布局",
            UiKind.Label => "文本", UiKind.Button => "按钮", UiKind.Toggle => "开关",
            UiKind.Input => "输入框", UiKind.Slider => "滑动条", UiKind.Progress => "进度条",
            UiKind.Dropdown => "下拉列表", UiKind.Scroll => "滚动视图", UiKind.Image => "图片", _ => node.Kind.ToString()
        });
        TextField("名称", "层级中的控件名称。", () => node.Name, s => node with { Name = s.Trim() });
        TextField("绑定 ID", "供 C# 脚本查找控件。布局内必须唯一，更名后请同步更新绑定代码。", () => node.Id, s => node with { Id = s.Trim() });
        Toggle("可见", "隐藏此控件及其子控件。仍可从层级中选中。", node.Visible, v => node with { Visible = v });
        Toggle("可交互", "关闭后仍显示控件，但不响应用户操作。", node.Enabled, v => node with { Enabled = v });
        TextField("悬停提示", "玩家将鼠标停在控件上时显示的帮助文字。", () => node.Tooltip, s => node with { Tooltip = s });

        if (node.Style is { } style)
            fields.Children.Add(Label($"共享样式 · {style}", Mint, 12));
        if (node.TemplateId is { } template)
        {
            var link = Label($"模板  ·  {template}\n子项绑定  {node.Id}/控件ID", Mint, 12);
            link.TextWrapping = TextWrapping.Wrap;
            Help(link, "共享控件", "在顶部模板菜单中编辑共享内容。面板外观和位置由当前实例单独保存。");
            fields.Children.Add(link);
        }
        if (node.Kind == UiKind.Button || node.Kind == UiKind.Panel && node.WorldTarget == null)
            Number("过渡时间", "毫秒，0 关闭。屏幕面板淡入淡出，按钮悬停与按压时过渡。", () => node.FadeMs,
                v => node with { FadeMs = (int)Math.Round(v) });
        Section("布局");
        if (node.Kind == UiKind.Panel)
        {
            Placement();
            Number("水平偏移", "相对锚点或投影点的水平偏移，单位为逻辑像素，向右为正。", () => node.X, v => node with { X = v });
            Number("垂直偏移", "相对锚点或投影点的垂直偏移，单位为逻辑像素，向下为正。", () => node.Y, v => node with { Y = v });
        }
        Number("宽度", "固定宽度，清空后自动布局。", () => node.Width, v => node with { Width = v }, () => node with { Width = null });
        Number("高度", "固定高度，清空后自动布局。", () => node.Height, v => node with { Height = v }, () => node with { Height = null });
        if (node.Kind is UiKind.Row or UiKind.Column or UiKind.Scroll or UiKind.Panel)
            Number("子项间距", "相邻子控件之间的距离。", () => node.Spacing, v => node with { Spacing = v });
        const string colorHelp = "输入 #RRGGBB 或 #AARRGGBB。前两位 AA 表示透明度，00 全透明，FF 不透明。";
        if (node.Kind == UiKind.Panel)
        {
            if (node.WorldTarget == null)
                Number("外边距", "面板与锚定边缘之间的距离。", () => node.Margin, v => node with { Margin = v });
            Number("内边距", "面板边缘到内容的留白。", () => node.Padding, v => node with { Padding = v });
            Section("外观");
            Number("圆角", "背景圆角半径，设为 0 使用直角。", () => node.Radius, v => node with { Radius = v });
            TextField("背景色", colorHelp, () => node.Background, s => node with { Background = s.Trim() }, color: true);
        }
        if (node.Kind is UiKind.Panel or UiKind.Row or UiKind.Column or UiKind.Scroll) return root;
        Section("内容");
        if (node.Kind is UiKind.Label or UiKind.Button or UiKind.Toggle)
            TextField("文本", "玩家在游戏中看到的文字。", () => node.Text, s => node with { Text = s });
        switch (node.Kind)
        {
            case UiKind.Image:
                Add("项目图片", "从项目 UI 目录选择 PNG 文件。", Btn("选择 PNG…", pickImage));
                TextField("图片路径", "项目 UI 目录下的 PNG 文件，导出时自动复制布局引用的图片。",
                    () => node.ImagePath, s => node with { ImagePath = s.Trim().Replace('\\', '/') }, placeholder: "UI/health.png");
                TextField("九宫格", "四边相同的源像素宽度。0 等比缩放，正值保留四角并拉伸边框和中心。",
                    () => node.Slice.ToString(CultureInfo.InvariantCulture), s =>
                    {
                        if (!NumericExpression.TryDouble(s, node.Slice, out var value) || value != Math.Truncate(value) ||
                            value < 0 || value > 2047) throw new InvalidDataException("请使用 0–2047 的整数边宽。");
                        return node with { Slice = (int)value };
                    }, number: true, integer: true);
                break;
            case UiKind.Label:
                Number("字号", "字体大小，支持 6 到 512。", () => node.FontSize, v => node with { FontSize = v });
                Toggle("加粗", "突出显示文字。", node.Bold, v => node with { Bold = v });
                TextField("文字颜色", colorHelp, () => node.Color, s => node with { Color = s.Trim() }, color: true);
                break;
            case UiKind.Toggle:
                Toggle("默认勾选", "游戏开始时的开关状态。", node.Checked, v => node with { Checked = v });
                break;
            case UiKind.Input:
                TextField("初始文本", "输入框的初始内容。", () => node.Text, s => node with { Text = s });
                TextField("占位提示", "输入框为空时显示的提示。", () => node.Placeholder, s => node with { Placeholder = s });
                break;
            case UiKind.Slider:
            case UiKind.Progress:
                if (node.Kind == UiKind.Slider)
                    Number("最小值", "须小于最大值。", () => node.Min, v => node with { Min = v });
                Number("最大值", "须大于最小值。进度条从 0 开始。", () => node.Max, v => node with { Max = v });
                Number("初始值", "设置游戏开始时的值，不能超出上下限。", () => node.Value, v => node with { Value = v });
                break;
            case UiKind.Dropdown:
                TextField("选项", "每行一项。按 Ctrl+Enter 或点击别处应用。", () => string.Join('\n', node.Options), s =>
                {
                    var options = s.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                    return node with { Options = options };
                }, multiline: true);
                TextField("初始索引", "从 0 开始，-1 表示不预选。删除选项前请先调整索引。",
                    () => node.Index.ToString(CultureInfo.InvariantCulture), s =>
                        NumericExpression.TryInt(s, node.Index, out int index) ? node with { Index = index } :
                            throw new InvalidDataException("选项索引必须为整数。"), number: true, integer: true);
                break;
        }
        return root;
    }
}
