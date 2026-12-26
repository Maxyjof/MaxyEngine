using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Maxy.Runtime;
using PathShape = Avalonia.Controls.Shapes.Path;

namespace Maxy.Studio;

sealed partial class Studio
{
    readonly HashSet<Guid> foldedNodes = [];
    readonly List<int> visibleNodes = [];
    Guid? selectionAnchor;
    bool sceneFolded;

    static Control SearchField(TextBox input, string placeholder)
    {
        input.PlaceholderText = placeholder;
        input.Height = 19;
        input.MinHeight = 0;
        input.Padding = new Thickness(22, 0, 20, 0);
        input.BorderThickness = new Thickness(1);
        input.BorderBrush = Ink("262626");
        input.Background = Ink("303134");
        input.CornerRadius = new CornerRadius(8);
        input.VerticalContentAlignment = VerticalAlignment.Center;
        var magnifier = VectorIcon("M13 13 L18 18 M8 1 A7 7 0 1 1 7.99 1", "B4B4B4", 11);
        magnifier.HorizontalAlignment = HorizontalAlignment.Left;
        magnifier.Margin = new Thickness(6, 0, 0, 0);
        magnifier.IsHitTestVisible = false;
        var clear = Btn("", () => { input.Text = ""; input.Focus(); });
        clear.Content = VectorIcon("M1 1 L9 9 M1 9 L9 1", "D0D0D0", 8);
        clear.HorizontalAlignment = HorizontalAlignment.Right;
        clear.Margin = new(0, 0, 2, 0);
        clear.Background = Brushes.Transparent;
        clear.Padding = default;
        clear.Width = clear.Height = 17;
        clear.MinHeight = clear.MinWidth = 0;
        clear.IsVisible = !string.IsNullOrEmpty(input.Text);
        input.TextChanged += (_, _) => clear.IsVisible = !string.IsNullOrEmpty(input.Text);
        ToolTip.SetTip(clear, "清空搜索");
        return new Grid { Margin = new(5, 0, 6, 0), Children = { input, magnifier, clear } };
    }

    static Control TreeArrow(bool right = false) => new PathShape
    {
        Data = Geometry.Parse(right ? "M0 0 L6 4 0 8 Z" : "M0 0 L8 0 4 6 Z"),
        Fill = Ink("C9C9C9"),
        Width = right ? 6 : 8,
        Height = right ? 8 : 6,
        VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Center
    };

    static Control ObjectGlyph() => new Grid
    {
        Width = 14,
        Height = 14,
        HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Center,
        Children =
        {
            new PathShape { Data = Geometry.Parse("M0 3 L7 0 14 3 7 6.5 Z"), Fill = Ink("E1E1E1") },
            new PathShape { Data = Geometry.Parse("M0 4 L6.5 7.5 6.5 14 0 10.5 Z"), Fill = Ink("BDBDBD") },
            new PathShape { Data = Geometry.Parse("M14 4 L7.5 7.5 7.5 14 14 10.5 Z"), Fill = Ink("959595") }
        }
    };

    void HierarchyMenu(Control anchor, bool row)
    {
        var menu = new ContextMenu { Placement = row ? PlacementMode.Pointer : PlacementMode.BottomEdgeAlignedLeft };
        var options = menu.Items;
        if (row)
        {
            var add = new MenuItem { Header = "添加对象", IsEnabled = view.Game == null };
            menu.Items.Add(add);
            options = add.Items;
            menu.Items.Add(new Separator());
            void Command(string caption, Action run, string key)
            {
                var item = new MenuItem { Header = caption, InputGesture = KeyGesture.Parse(key) };
                item.Click += (_, _) => run();
                menu.Items.Add(item);
            }
            if (view.Game == null)
            {
                Command("复制", Duplicate, "Ctrl+D");
                Command("删除", Delete, "Delete");
            }
            Command("聚焦", view.FrameSelection, "F");
        }
        foreach (var prefab in project.Module.Prefabs)
        {
            var item = new MenuItem { Header = prefab.Title, Icon = ObjectGlyph() };
            item.Click += (_, _) => { sceneFolded = false; Add(prefab); };
            options.Add(item);
        }
        menu.Open(anchor);
    }

    Control Hierarchy()
    {
        var panel = new Grid { Background = Ink(PanelColor), RowDefinitions = new("25,*"), ClipToBounds = true };
        var filter = SearchField(search, "搜索对象或组件");
        search.TextChanged += (_, _) => Tree();
        search.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { search.Text = ""; view.Focus(); e.Handled = true; }
            if (e.Key == Key.Enter && visibleNodes.Count > 0) { Select([visibleNodes[0]], false); view.Focus(); e.Handled = true; }
        };
        ToolTip.SetTip(search, "按名称、类型或组件搜索。输入 t:Sway 仅查找类型或组件。");
        var create = Btn("", () => { });
        var icons = Row(5);
        icons.Children.Add(VectorIcon("M1 8 H15 M8 1 V15", White, 13));
        icons.Children.Add(TreeArrow());
        create.Padding = new Thickness(0);
        create.Height = 22;
        create.Width = 36;
        create.Background = Brushes.Transparent;
        create.Content = icons;
        ToolTip.SetTip(create, "添加对象");
        create.Click += (_, _) => { if (!Locked()) HierarchyMenu(create, false); };
        var toolbar = Box(Columns("36,*", create, filter), "404040", 0);
        toolbar.BorderBrush = Ink("222222");
        toolbar.BorderThickness = new Thickness(0, 0, 0, 1);
        Put(panel, toolbar, 0);
        tree.Spacing = 0;
        tree.Margin = new Thickness(0);
        Put(panel, new ScrollViewer
        {
            Content = tree,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        }, 0, 1);
        return panel;
    }

    static Button Twist(bool folded, Action run)
    {
        var b = Btn("", run);
        b.Width = 14;
        b.Height = 18;
        b.Padding = new Thickness(0);
        b.Background = Brushes.Transparent;
        b.Content = TreeArrow(folded);
        ToolTip.SetTip(b, folded ? "展开" : "折叠");
        return b;
    }

    void Tree()
    {
        tree.Children.Clear();
        visibleNodes.Clear();
        var nodes = view.Scene.Items;
        var prefabs = project.Module.Prefabs.ToDictionary(p => p.Kind);
        var grouped = nodes.Select((n, i) => (n, i)).ToLookup(a => a.n.Parent);
        var query = search.Text?.Trim() ?? "";
        bool filter = query.Length > 0;
        var matches = new HashSet<Guid>();
        var context = new HashSet<Guid>();
        if (filter)
        {
            var byId = nodes.ToDictionary(n => n.Id);
            bool typeOnly = query.StartsWith("t:", StringComparison.OrdinalIgnoreCase);
            var term = typeOnly ? query[2..].Trim() : query;
            bool Hit(string s) => s.Contains(term, StringComparison.OrdinalIgnoreCase);
            foreach (var node in nodes)
            {
                if ((typeOnly || !Hit(node.Name)) && !Hit(node.Kind) && !Hit(prefabs[node.Kind].Title) &&
                    !Hit(node.Script) && !node.Components.Keys.Any(k => Hit(k) || Hit(Playback.Title(project.Module, k)))) continue;
                matches.Add(node.Id);
                for (var parent = node.Parent; parent is Guid id && context.Add(id); parent = byId[id].Parent) { }
            }
        }

        var root = Label(Path.GetFileNameWithoutExtension(project.ScenePath) + (view.Game != null ? "    试玩" : saved == view.Scene ? "" : "*"), White, 12, true);
        root.TextTrimming = TextTrimming.CharacterEllipsis;
        var counter = Label(filter ? $"{matches.Count}/{nodes.Length}" : nodes.Length.ToString(), "A9A9A9", 11);
        var toggleScene = Twist(sceneFolded && !filter, () => { sceneFolded = !sceneFolded; Tree(); });
        toggleScene.IsEnabled = !filter;
        var heading = Columns("16,20,*,Auto", toggleScene, VectorIcon("M1 5 L9 1 17 5 9 9 Z M1 9 L9 13 17 9 M1 13 L9 17 17 13", White, 13), root, counter);
        heading.Height = 20;
        heading.Margin = new Thickness(5, 0, 8, 0);
        tree.Children.Add(Box(heading, "424242", 0));
        if (!filter && sceneFolded) return;
        if (nodes.Length == 0 || (filter && matches.Count == 0))
        {
            tree.Children.Add(Box(Label(filter ? "没有匹配对象" : "点击左上角 + 创建对象", Gray, 12), PanelColor, 12));
            return;
        }

        void Branch(Guid? parent, int depth)
        {
            foreach (var (node, index) in grouped[parent])
            {
                if (filter && !matches.Contains(node.Id) && !context.Contains(node.Id)) continue;
                visibleNodes.Add(index);
                bool selected = view.Selection.Contains(index);
                var p = prefabs[node.Kind];
                bool hasChildren = grouped.Contains(node.Id);
                bool folded = foldedNodes.Contains(node.Id) && !filter;
                var prefix = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 0, 0, 0) };
                for (int level = 0; level <= Math.Min(5, depth); level++)
                    prefix.Children.Add(new Border { Background = Ink(selected ? "3F668A" : "454545"), Width = 1, Margin = new Thickness(6, 0, 7, 0) });
                if (hasChildren)
                {
                    var toggle = Twist(folded, () => { if (!foldedNodes.Add(node.Id)) foldedNodes.Remove(node.Id); Tree(); });
                    toggle.IsEnabled = !filter;
                    prefix.Children.Add(toggle);
                }
                else prefix.Children.Add(new Border { Width = 14 });
                var name = Label(node.Name, selected ? "FFFFFF" : filter && !matches.Contains(node.Id) ? "9A9A9A" : "D5D5D5", 12);
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                var entry = Columns("18,*,Auto", ObjectGlyph(), name);
                if (node.Components.Count != 0 || !string.IsNullOrEmpty(node.Script))
                {
                    var scripts = node.Components.Keys.Select(k => k + (node.DisabledComponents.Contains(k) ? "（已禁用）" : ""))
                        .Append(node.Script).Where(k => !string.IsNullOrEmpty(k));
                    var glyph = VectorIcon("M5 3 L0 8 5 13 M11 3 L16 8 11 13 M10 0 L6 16",
                        node.DisabledComponents.Count == node.Components.Count && string.IsNullOrEmpty(node.Script) ? "979797" : "A5D6A9", 13);
                    ToolTip.SetTip(glyph, string.Join("  ·  ", scripts));
                    Put(entry, glyph, 2);
                }
                entry.Margin = new Thickness(2, 0, 6, 0);
                entry.Background = Brushes.Transparent;
                ToolTip.SetTip(entry, $"{node.Name}  ·  {p.Title}    双击聚焦");
                var cell = Box(Columns("Auto,*", prefix, entry), selected ? "2B5D87" : PanelColor, 0);
                cell.Height = 20;
                if (!selected)
                {
                    cell.PointerEntered += (_, _) => cell.Background = Ink("444444");
                    cell.PointerExited += (_, _) => cell.Background = Ink(PanelColor);
                }
                cell.ContextRequested += (_, e) =>
                {
                    e.Handled = true;
                    if (!view.Selection.Contains(index)) Select([index], false);
                    HierarchyMenu(tree, true);
                };
                entry.PointerPressed += (_, e) =>
                {
                    if (!e.GetCurrentPoint(entry).Properties.IsLeftButtonPressed) return;
                    int start = selectionAnchor.HasValue ? visibleNodes.FindIndex(i => nodes[i].Id == selectionAnchor.Value) : -1;
                    if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) && start >= 0)
                    {
                        int end = visibleNodes.IndexOf(index);
                        Select(visibleNodes.GetRange(Math.Min(start, end), Math.Abs(start - end) + 1).ToArray(), false);
                    }
                    else
                    {
                        selectionAnchor = node.Id;
                        Select([index], e.KeyModifiers.HasFlag(KeyModifiers.Control));
                    }
                    if (e.ClickCount == 2) view.FrameSelection();
                    view.Focus();
                    e.Handled = true;
                };
                tree.Children.Add(cell);
                if (hasChildren && !folded) Branch(node.Id, depth + 1);
            }
        }
        Branch(null, 0);
    }
}
