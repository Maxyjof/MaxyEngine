using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Maxy.Presentation;
using Maxy.Runtime;
using UI = Maxy.Runtime.GameUI;

namespace Maxy.Studio;

sealed partial class Studio
{
    readonly Border uiHost = new() { IsVisible = false };
    readonly Border uiMenu = new() { IsVisible = false };
    readonly Button uiSwitch = Btn("", () => { });
    LayoutEditor? designer;
    bool Designing => uiHost.IsVisible;
    bool returnToUI;

    void SetDesigning(bool active)
    {
        keys.Clear();
        view.CancelNavigation();
        tutorial.IsVisible = false;
        dock.IsVisible = menuHost.IsVisible = extensionBar.IsVisible = !active;
        uiHost.IsVisible = uiMenu.IsVisible = active;
        uiSwitch.Content = active ? "返回场景" : "UI 设计";
        uiSwitch.Background = Ink(active ? Blue : "414244");
        if (active) designer!.FocusCanvas();
        else view.Focus();
    }

    void OpenUIDesigner()
    {
        try
        {
            if (view.Game != null) { Log("请先停止试玩，再编辑游戏 UI。", LogLevel.Warning); return; }
            CommitInspectorEdit();
            if (designer == null)
            {
                var editor = new LayoutEditor(this);
                uiHost.Child = editor.Surface;
                uiMenu.Child = editor.MenuBar();
                designer = editor;
            }
            SetDesigning(true);
        }
        catch (Exception ex) { Log(ex.GetBaseException().Message, LogLevel.Error, ex.ToString()); }
    }

    async Task ShowUIDesigner(string verify)
    {
        OpenUIDesigner();
        if (!Designing || designer == null) throw new Exception("UI workspace did not open");
        await designer.Verify(verify);
        SetDesigning(false);
        if (!dock.IsVisible || uiHost.IsVisible) throw new Exception("Scene did not resume");
        OpenUIDesigner();
        if (!Designing || designer.Dirty) throw new Exception("Layout did not survive workspace switch");
        ToggleSession();
        if (Designing || view.Game == null) throw new Exception("UI workspace play failed");
        await Task.Delay(420);
        ToggleSession();
        if (!Designing || view.Game != null) throw new Exception("UI workspace did not resume after play");
        SetDesigning(false);
    }

    sealed partial class LayoutEditor
    {
        const string Body = "2B2C2F", Head = "353639";
        static readonly (int Width, int Height)[] Sizes = [(960,540), (1280,720), (1920,1080), (1024,768), (540,960), (1080,1920)];
        readonly string root;
        readonly Stack<Snapshot> undo = [], redo = [];
        readonly StackPanel tree = new();
        readonly Border properties = new();
        readonly GameCanvas canvas = new() { EditMode = true };
        readonly Grid stage = new() { Focusable = true, ClipToBounds = true, Background = Ink("343D47") };
        readonly Border outline = new()
        {
            IsHitTestVisible = false, BorderThickness = new(2), BorderBrush = Ink("68CEFF"),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top
        };
        readonly TextBlock status = Label("", Gray, 12), file = Label("", Gray, 12), size = Label("", Gray, 12);
        readonly Button saveButton, undoButton, redoButton, up, down, copy, remove, preview, create;
        readonly Control welcome;
        readonly Grid commands;
        readonly GuideGrid guides = new();
        readonly ComboBox resolution;
        readonly HashSet<string> collapsed = [];
        string path;
        string activeFile = UiDocument.FileName;
        string? disk;
        UiDocument document, full, saved;
        string? selected;
        bool interactive, confirming;
        Manipulation? drag;
        UI.Root? layout;
        readonly Studio Window;
        internal Grid Surface { get; }

        static Button Tool(string icon, string title, string tip, Action run, bool accent = false)
        {
            var b = Command(icon, title, tip, run, accent);
            b.Height = 28;
            b.Padding = new Thickness(8, 2);
            b.Focusable = true;
            return b;
        }

        public LayoutEditor(Studio owner)
        {
            root = owner.project.Root;
            canvas.ProjectRoot = root;
            path = Path.Combine(root, UiDocument.FileName);
            disk = ReadDisk();
            document = full = saved = UiDocument.Load(root, activeFile) ?? new();
            selected = document.Panels.FirstOrDefault()?.Id;
            Window = owner;
            var shell = new Grid { RowDefinitions = new("46,1,*,1,33") };
            Surface = shell;
            shell.Background = Ink("1F2023");
            var tools = Row(5);
            saveButton = Tool(DiskPath, "保存", "保存项目 UI   Ctrl+S", Save, true);
            undoButton = Tool("M7 3L1 9L7 15 M1 9H12Q19 9 18 17", "", "撤销   Ctrl+Z", () => History(undo, redo));
            redoButton = Tool("M13 3L19 9L13 15 M19 9H8Q1 9 2 17", "", "重做   Ctrl+Y", () => History(redo, undo));
            tools.Children.Add(saveButton);
            tools.Children.Add(Tool(RefreshIcon, "重载", "从磁盘重新加载布局", Reload));
            tools.Children.Add(undoButton); tools.Children.Add(redoButton);
            templates = Tool(StackIcon, "模板 ▾", "将当前面板设为模板、添加实例或编辑共享内容。", TemplateMenu);
            tools.Children.Add(templates);
            AddAssetTools(tools);
            var modes = Row(7);
            resolution = new ComboBox
            {
                Width = 136, Height = 28, MinHeight = 0, FontSize = 12, Padding = new(8,0),
                VerticalContentAlignment = VerticalAlignment.Center,
                ItemsSource = Sizes.Select(s => $"{s.Width} × {s.Height}").ToArray(), SelectedIndex = 0
            };
            Describe(resolution, "预览不同的画布大小，不会修改项目输出分辨率。");
            resolution.SelectionChanged += (_, _) => Resize();
            preview = Tool(PlayPath, "交互预览", "测试控件交互。退出预览后恢复初始值，不执行项目脚本。", TogglePreview);
            modes.Children.Add(Label("画布", Gray, 12)); modes.Children.Add(resolution); modes.Children.Add(preview);
            file.TextTrimming = TextTrimming.CharacterEllipsis;
            file.Margin = new(16,0);
            ToolTip.SetTip(file, path);
            var top = Columns("172,Auto,*,Auto", Caption(GameIcon,"游戏 UI 设计器",White,17), tools, file, modes);
            top.Margin = new(15,0);
            Put(shell, Box(top, Head, 0), 0);

            var left = new Grid { RowDefinitions = new("39,*,41"), Background = Ink(Body) };
            create = Tool("M2 10H18M10 2V18", "添加", "添加面板，或在当前容器内添加控件。", AddMenu);
            var title = Columns("*,Auto", Caption(StackIcon, "层级", White, 14), create);
            title.Margin = new(12,0,8,0);
            Put(left, Box(title, Head, 0), 0);
            Put(left, new ScrollViewer { Content = tree, Padding = new(0,6) }, 0, 1);
            up = Tool("M3 10L10 3L17 10M10 3V18", "", "向上移动   Alt+↑", () => Reorder(-1));
            down = Tool("M3 10L10 17L17 10M10 17V2", "", "向下移动   Alt+↓", () => Reorder(1));
            copy = Tool("M2 2H13V6M6 13H2V2M6 6H18V18H6Z", "复制", "复制整个子树   Ctrl+D", Duplicate);
            remove = Tool("M2 5H18M7 5V2H13V5M4 5L5 18H15L16 5M8 8V15M12 8V15", "删除", "删除选中的控件及子控件   Delete", Delete);
            commands = Columns("35,35,*,*", up, down, copy, remove);
            commands.Margin = new(8,6);
            Put(left, Box(commands,Head,0), 0, 2);
            var right = new Grid { RowDefinitions = new("39,*"), Background = Ink(Body) };
            Put(right, Box(Caption(GearIcon, "检查器", White, 14), Head, 11), 0);
            Put(right, properties, 0, 1);

            var middle = new Grid { RowDefinitions = new("39,*,35"), Background = Ink("202124") };
            var guideButton = Tool(GridPath, "参考线", "显示画布网格、中心轴和安全区参考线。", () =>
                { guides.IsVisible = !guides.IsVisible; });
            var bar = Columns("*,Auto", size, guideButton);
            bar.Margin = new(12,0,8,0);
            Put(middle, Box(bar, "303135", 0), 0);
            stage.Children.Add(guides); stage.Children.Add(canvas); stage.Children.Add(outline);
            BuildHandles();
            var fit = new Viewbox { Child = stage, Stretch = Stretch.Uniform, Margin = new(16) };
            fit.SizeChanged += (_, _) => UpdateSize(fit);
            Put(middle, fit, 0, 1);
            welcome = StartPanel();
            Put(middle, welcome, 0, 1);
            var tips = Label("拖动面板边点缩放    ·    Shift 网格    ·    Alt 暂停吸附", Gray, 12);
            tips.Margin = new(12,0); tips.TextTrimming = TextTrimming.CharacterEllipsis;
            Put(middle, tips, 0, 2);
            Put(shell, Columns("225,1,*,1,280", left, new Border(), middle, new Border(), right), 0, 2);
            status.TextTrimming = TextTrimming.CharacterEllipsis;
            var footer = Columns("*,Auto", status, Label("保存后在下次试玩时加载", Gray, 12));
            footer.Margin = new(12,0);
            Put(shell, Box(footer,Head,0), 0, 4);
            Resize();
            canvas.LayoutUpdated += (_, _) => Locate();
            canvas.PointerPressed += BeginDrag;
            canvas.PointerMoved += MoveDrag;
            canvas.PointerReleased += (_, e) => { if (drag?.Pointer == e.Pointer) EndDrag(true); };
            canvas.PointerCaptureLost += (_, _) => EndDrag(false);
            Refresh();
        }


        static readonly (string Name, string Icon)[] Kinds =
        [
            ("面板", GameIcon), ("水平布局", "M1 3H8V17H1Z M12 3H19V17H12Z"),
            ("垂直布局", "M2 1H18V8H2Z M2 12H18V19H2Z"),
            ("文本", "M3 5V2H17V5M10 2V18M6 18H14"), ("按钮", "M1 4H19V16H1Z M6 10H14"),
            ("开关", "M2 2H18V18H2Z M5 10L9 14L15 6"),
            ("滑动条", "M1 10H9M15 10H19M9 6H15V14H9Z"), ("进度条", "M1 6H19V14H1Z M4 10H11"),
            ("输入框", "M1 4H19V16H1Z M5 7V13"), ("下拉框", "M1 4H19V16H1Z M11 9L14 12L17 9"),
            ("图片", "M2 3H18V17H2Z M2 15L8 9L12 13L15 10L18 13 M13 6H15V8H13Z"),
            ("滚动视图", "M2 2H18V18H2Z M5 6H12 M5 10H12 M5 14H12 M15 5V11")
        ];

        static UiNode Make(UiKind kind)
        {
            string name = Kinds[(int)kind].Name;
            return new()
            {
                Kind = kind, Name = name,
                Text = kind is UiKind.Label or UiKind.Button or UiKind.Toggle ? name : "",
                Value = kind is UiKind.Slider or UiKind.Progress ? 60 : 0,
                Width = kind == UiKind.Panel ? 256 : null,
                Height = kind switch { UiKind.Scroll => 160, UiKind.Image => 96, _ => null },
                Placeholder = kind == UiKind.Input ? "请输入内容" : "",
                Anchor = UI.Anchor.Center
            };
        }

        Control StartPanel()
        {
            var buttons = Row(10);
            buttons.Children.Add(Tool(GameIcon, "空白面板", "从一个面板开始", () => Add(UiKind.Panel)));
            buttons.Children.Add(Tool(GridPath, "示例布局", "添加可编辑的任务与设置面板", Example, true));
            var box = new StackPanel { Spacing = 14, Margin = new(18) };
            box.Children.Add(Label("创建项目界面", White, 18, true));
            box.Children.Add(Label("使用上方布局菜单切换项目中的界面文件", Gray, 12));
            box.Children.Add(buttons);
            var card = Box(box, Body, 5, 5);
            card.HorizontalAlignment = HorizontalAlignment.Center;
            card.VerticalAlignment = VerticalAlignment.Center;
            return card;
        }

        void Example()
        {
            var hud = Make(UiKind.Panel) with
            {
                Name = "任务进度", Id = "mission", Anchor = UI.Anchor.TopLeft, Width = 212, Padding = 16,
                Children = [
                    Make(UiKind.Label) with { Text = "探索海岸    3 / 5", Name = "任务名称", Id = "objective", Bold = true },
                    Make(UiKind.Progress) with { Name = "进度", Id = "progress" }
                ]
            };
            var menu = Make(UiKind.Panel) with
            {
                Id = "settings", Name = "游戏设置", Width = 296, Padding = 22, Spacing = 14,
                Background = "#F720252D", Children = [
                    Make(UiKind.Label) with { Name = "标题", Text = "游戏设置", FontSize = 22, Bold = true },
                    Make(UiKind.Label) with { Name = "音量说明", Text = "音乐音量", Color = "#A8BDC9" },
                    Make(UiKind.Slider) with { Name = "音量", Id = "volume", Value = 72 },
                    Make(UiKind.Toggle) with { Name = "提示", Id = "tips", Text = "显示任务提示", Checked = true },
                    Make(UiKind.Dropdown) with { Name = "难度", Id = "difficulty", Options = ["休闲", "标准", "挑战"], Index = 1 },
                    Make(UiKind.Button) with { Name = "应用设置", Id = "apply", Text = "应用设置" }
                ]
            };
            Change(document with { Panels = [hud, menu] }, menu.Id);
            Notify("示例只定义外观与初始值。通过 IUiController 绑定按钮和选项。");
        }

        void Resize()
        {
            if (resolution.SelectedIndex < 0) return;
            var (w,h) = Sizes[resolution.SelectedIndex];
            stage.Width = w; stage.Height = h;
            size.Text = $"适配画布    ·    {w} × {h}";
        }

        void UpdateSize(Control fit)
        {
            if (fit.Bounds.Width > 0 && fit.Bounds.Height > 0)
                size.Text = $"适配画布    ·    {Math.Min(fit.Bounds.Width / stage.Width, fit.Bounds.Height / stage.Height):P0}";
        }

        sealed class GuideGrid : Control
        {
            public override void Render(DrawingContext context)
            {
                var faint = new Pen(Ink("304D6076"));
                var axis = new Pen(Ink("608FA4BD"));
                var (w,h) = (Bounds.Width, Bounds.Height);
                for (double x = 0; x < w; x += 32) context.DrawLine(faint, new(x,0), new(x,h));
                for (double y = 0; y < h; y += 32) context.DrawLine(faint, new(0,y), new(w,y));
                context.DrawLine(axis, new(w/2,0), new(w/2,h));
                context.DrawLine(axis, new(0,h/2), new(w,h/2));
                context.DrawRectangle(null, axis, new Rect(w*.05,h*.05,w*.9,h*.9));
            }
        }

        readonly record struct Entry(UiNode Node, UiNode? Parent, UiNode Panel, int Depth, int Index);
        IEnumerable<Entry> Entries(bool visible = false)
        {
            return Walk(document.Panels, null, null, 0);
            IEnumerable<Entry> Walk(UiNode[] items, UiNode? parent, UiNode? panel, int depth)
            {
                for (int i = 0; i < items.Length; i++)
                {
                    var n = items[i];
                    yield return new(n, parent, panel ?? n, depth, i);
                    if (visible && collapsed.Contains(n.Id)) continue;
                    foreach (var child in Walk(n.Children, n, panel ?? n, depth + 1)) yield return child;
                }
            }
        }
        Entry? Current() => Entries().Where(x => x.Node.Id == selected).Cast<Entry?>().FirstOrDefault();

        UiDocument Replace(string? parent, UiNode[] children)
        {
            UiNode Visit(UiNode n) => n.Id == parent ? n with { Children = children } :
                n.Children.Length == 0 ? n : n with { Children = n.Children.Select(Visit).ToArray() };
            return document with { Panels = parent == null ? children : document.Panels.Select(Visit).ToArray() };
        }

        void AddMenu()
        {
            var menu = new ContextMenu();
            foreach (var kind in Enum.GetValues<UiKind>())
            {
                var (name, icon) = Kinds[(int)kind];
                var item = new MenuItem { Header = name, Icon = VectorIcon(icon, Gray, 14) };
                item.Click += (_, _) => Add(kind);
                menu.Items.Add(item);
            }
            menu.Open(create);
        }

        void Add(UiKind kind)
        {
            var item = Current();
            var parent = kind == UiKind.Panel ? null :
                item?.Node.Kind is UiKind.Panel or UiKind.Row or UiKind.Column or UiKind.Scroll ? item.Value.Node : item?.Parent;
            var n = Make(kind);
            if (parent?.TemplateId != null) { Notify("请在模板菜单中编辑共享内容。", true); return; }
            if (parent != null) collapsed.Remove(parent.Id);
            if (parent == null)
            {
                double shift = document.Panels.Length % 5 * 24;
                var panel = kind == UiKind.Panel ? n : Make(UiKind.Panel) with { Children = [n] };
                Change(document with { Panels = [..document.Panels, panel with { X = shift, Y = shift }] }, n.Id);
            }
            else Change(Replace(parent.Id, [..parent.Children, n]), n.Id);
        }

        void Reorder(int delta)
        {
            if (Current() is not { } entry) return;
            var children = (entry.Parent?.Children ?? document.Panels).ToArray();
            int i = entry.Index, j = i + delta;
            if (j < 0 || j >= children.Length) return;
            (children[i], children[j]) = (children[j], children[i]);
            Change(Replace(entry.Parent?.Id, children), selected);
        }

        void Duplicate()
        {
            if (Current() is not { } entry) return;
            UiNode Clone(UiNode n) => n with { Id = Guid.NewGuid().ToString("N"), Children = n.Children.Select(Clone).ToArray() };
            var copied = Clone(entry.Node) with { Name = entry.Node.Name + " 副本" };
            if (copied.Kind == UiKind.Panel) copied = copied with { X = copied.X + 16, Y = copied.Y + 16 };
            var children = (entry.Parent?.Children ?? document.Panels).ToList();
            children.Insert(entry.Index + 1, copied);
            Change(Replace(entry.Parent?.Id, children.ToArray()), copied.Id);
        }

        void Delete()
        {
            if (Current() is not { } entry) return;
            var children = (entry.Parent?.Children ?? document.Panels).Where(n => n.Id != selected).ToArray();
            Change(Replace(entry.Parent?.Id, children), children.ElementAtOrDefault(Math.Min(entry.Index, children.Length - 1))?.Id ?? entry.Parent?.Id);
        }

        void Change(UiDocument next, string? id, bool fromInspector = false)
        {
            UiDocument updated;
            try
            {
                updated = ApplyDocument(next);
                updated.Validate();
            }
            catch (InvalidDataException ex) when (!fromInspector) { Notify(ex.Message, true); return; }
            undo.Push(new(full, editing, selected));
            full = updated;
            redo.Clear();
            document = next;
            selected = id;
            Refresh(!fromInspector);
        }

        void Edit(Entry old, UiNode node, bool fromInspector)
        {
            var next = ReplaceNode(old, node);
            if (node.Style != null)
                next = next with { Styles = next.Styles.Select(s => s.Id == node.Style ? UiStyle.Capture(s.Id, node) : s).ToArray() };
            Change(next, node.Id, fromInspector);
        }

        UiDocument ReplaceNode(Entry old, UiNode node)
        {
            var siblings = (old.Parent?.Children ?? document.Panels).ToArray();
            siblings[old.Index] = node;
            return Replace(old.Parent?.Id, siblings);
        }

        void History(Stack<Snapshot> from, Stack<Snapshot> to)
        {
            if (!from.TryPop(out var state)) return;
            to.Push(new(full, editing, selected));
            (full, editing, selected) = state;
            document = ActiveDocument();
            Refresh();
        }

        internal bool Dirty => !ReferenceEquals(saved, full);
        void Notify(string message, bool error = false)
        {
            status.Text = message;
            status.Foreground = Ink(error ? "FFBA7B" : Gray);
            ToolTip.SetTip(status, message);
        }

        void Refresh(bool inspector = true)
        {
            layout = document.Build();
            canvas.Bind(layout);
            welcome.IsVisible = document.Panels.Length == 0 && !interactive;
            properties.IsEnabled = create.IsEnabled = commands.IsEnabled = !interactive;
            undoButton.IsEnabled = undo.Count != 0 && !interactive;
            redoButton.IsEnabled = redo.Count != 0 && !interactive;
            preview.IsEnabled = document.Panels.Length > 0;
            saveButton.IsEnabled = Dirty;
            templates.IsEnabled = !interactive;
            file.Text = DocumentTitle;
            Describe(templates, editing == null ? "制作模板、添加实例或编辑共享内容" : "点击返回主布局");
            templates.Content = editing == null ? "模板 ▾" : "← 返回布局";
            Select(selected, inspector);
        }

        UiNode Styled(UiNode n) => n.Style == null ? n : document.Styles.First(s => s.Id == n.Style).Apply(n);

        void Select(string? id, bool inspector = true)
        {
            selected = id;
            var entry = Current();
            tree.Children.Clear();
            foreach (var item in Entries(true))
            {
                var n = item.Node;
                var (caption, icon) = Kinds[(int)n.Kind];
                bool active = id == n.Id;
                var title = Label(string.IsNullOrEmpty(n.Name) ? caption : n.Name,
                    n.Visible ? White : Gray, 12, active);
                title.TextTrimming = TextTrimming.CharacterEllipsis;
                if (n.TemplateId != null) title.Text = "◇  " + title.Text;
                var row = Btn("", () => Select(n.Id));
                row.Height = 28;
                row.Focusable = true;
                row.HorizontalAlignment = row.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                row.Padding = default;
                row.Content = Columns("24,*", VectorIcon(icon, active ? White : Mint, 14), title);
                row.Background = Brushes.Transparent;
                Describe(row, caption + "   ·   " + n.Id);
                var fold = Btn(collapsed.Contains(n.Id) ? "›" : "⌄", () =>
                {
                    if (!collapsed.Add(n.Id)) collapsed.Remove(n.Id);
                    Select(selected, false);
                });
                fold.IsVisible = n.Children.Length != 0;
                fold.Padding = default;
                fold.Background = Brushes.Transparent;
                var line = Box(Columns("20,*",fold,row), active ? Blue : Body, 0);
                line.Padding = new(5 + Math.Min(9, item.Depth) * 15,0,5,0);
                BindTreeDrag(line, row, item);
                tree.Children.Add(line);
                if (active) line.Loaded += (_, _) => line.BringIntoView();
            }
            copy.IsEnabled = remove.IsEnabled = entry != null;
            up.IsEnabled = entry?.Index > 0;
            down.IsEnabled = entry is { } x && x.Index + 1 < (x.Parent?.Children ?? document.Panels).Length;
            if (inspector)
                properties.Child = entry == null ? Box(Label("选择一个控件以编辑属性",Gray,12),Body,16)
                    : BuildUIInspector(Styled(entry.Value.Node), Window.view.Scene.Items, PickImage, n =>
                    {
                        if (Current() is { } prior) Edit(prior, n, prior.Node.WorldTarget == n.WorldTarget);
                    });
            Notify(interactive ? "交互预览    ·    退出预览将重置输入值" :
                entry is { } e ? $"{e.Panel.Name}   /   {e.Node.Name}      ·      {e.Node.Id}" : "请选择控件或添加面板");
            Locate();
        }

        void Locate()
        {
            if (interactive || selected == null || canvas.ElementBounds(selected) is not { } rect)
            {
                outline.IsVisible = handles.IsVisible = false;
                return;
            }
            PositionHandles(rect);
            outline.IsVisible = true;
            outline.Margin = new(rect.X - 2, rect.Y - 2, 0, 0);
            outline.Width = rect.Width + 4;
            outline.Height = rect.Height + 4;
        }


        void BeginDrag(object? sender, PointerPressedEventArgs e)
        {
            if (interactive || !e.GetCurrentPoint(canvas).Properties.IsLeftButtonPressed) return;
            canvas.Focus();
            var point = e.GetPosition(canvas);
            var hit = canvas.HitElement(point);
            var id = !string.IsNullOrEmpty(hit?.Id) ? hit.Id.Split('/')[0] :
                document.Panels.LastOrDefault(p => canvas.ElementBounds(p.Id)?.Contains(point) == true)?.Id;
            Select(id);
            if (Current() is not { } item) return;
            if (canvas.ElementBounds(item.Panel.Id) is not { } box) return;
            StartManipulation(item.Panel, box, point, e.Pointer, 0, 0);
            e.Pointer.Capture(canvas);
            e.Handled = true;
        }

        void MoveDrag(object? sender, PointerEventArgs e)
        {
            if (drag is not { } d || d.Pointer != e.Pointer || layout?.Find<UI.Panel>(d.Panel.Id) is not { } panel) return;
            UpdateManipulation(d, panel, e.GetPosition(canvas), e.KeyModifiers);
        }

        void EndDrag(bool commit)
        {
            if (drag is not { } d) return;
            drag = null;
            horizontalGuide.IsVisible = verticalGuide.IsVisible = false;
            if (d.Pointer.Captured == canvas) d.Pointer.Capture(null);
            if (d.Next == d.Panel) return;
            if (!commit) { Refresh(); return; }
            Change(document with { Panels = document.Panels.Select(p => p == d.Panel ? d.Next : p).ToArray() }, selected);
        }

        void TogglePreview()
        {
            interactive = !interactive;
            canvas.EditMode = !interactive;
            preview.Background = Ink(interactive ? Blue : "484848");
            preview.Content = Caption(interactive ? PausePath : PlayPath, interactive ? "退出预览" : "交互预览", White, 13);
            guides.IsVisible = !interactive;
            Refresh();
        }

        internal void Keys(object? sender, KeyEventArgs e)
        {
            if (HandleTreeDragKey(e)) return;
            if (drag != null)
            {
                if (e.Key == Key.Escape) EndDrag(false);
                return;
            }
            if (e.Key == Key.S && e.KeyModifiers == KeyModifiers.Control) { Save(); e.Handled = true; return; }
            if (Window.FocusManager?.GetFocusedElement() is TextBox) return;
            if (e.Key == Key.Escape && interactive) TogglePreview();
            else if (interactive) return;
            else if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.D) Duplicate();
            else if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.Z) History(undo,redo);
            else if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.Y) History(redo,undo);
            else if (e.KeyModifiers == KeyModifiers.Alt && e.Key == Key.Up) Reorder(-1);
            else if (e.KeyModifiers == KeyModifiers.Alt && e.Key == Key.Down) Reorder(1);
            else if (e.Key == Key.Delete) Delete();
            else return;
            e.Handled = true;
        }

        string? ReadDisk() => ReadDisk(path);

        static string? ReadDisk(string path)
        {
            var info = new FileInfo(path);
            if (!info.Exists) return null;
            if ((info.Attributes & FileAttributes.ReparsePoint) != 0 || info.Length > 4 * 1024 * 1024)
                throw new IOException("请确认布局文件是 4 MiB 以内的普通文件。");
            return File.ReadAllText(path);
        }

        void Save()
        {
            try
            {
                stage.Focus();
                if (disk != ReadDisk()) throw new IOException("文件已在外部修改。请先重载以防覆盖。");
                UiDocument.LoadProject(root, activeFile, full);
                full.Save(root, activeFile);
                disk = ReadDisk();
                saved = full;
                file.Text = DocumentTitle;
                saveButton.IsEnabled = false;
                Notify("已保存    " + path);
            }
            catch (Exception ex) { Notify(ex.GetBaseException().Message, true); }
        }

        async Task<bool> Confirm(bool close)
        {
            confirming = true;
            try
            {
                var dialog = new Window
                {
                    Title = "未保存的布局", Width = 368, Height = 132, Background = Ink(Body),
                    FontFamily = Window.FontFamily, CanResize = false, ShowInTaskbar = false,
                    WindowStartupLocation = WindowStartupLocation.CenterOwner
                };
                var options = Row();
                options.HorizontalAlignment = HorizontalAlignment.Right;
                options.Children.Add(Btn("取消", () => dialog.Close(false)));
                options.Children.Add(Btn("放弃修改", () => dialog.Close(true)));
                if (close) options.Children.Add(Btn("保存", () => { Save(); dialog.Close(!Dirty); }, true));
                dialog.Content = new StackPanel
                {
                    Margin = new(20), Spacing = 24,
                    Children = { Label(close ? "是否保存对游戏 UI 的更改？" : "重载将放弃当前布局更改，是否继续？"), options }
                };
                return await dialog.ShowDialog<bool>(Window);
            }
            finally { confirming = false; }
        }

        internal void FocusCanvas()
        {
            stage.Focus();
            // Scene objects may have been renamed, created or removed while the workspace was hidden.
            if (Current()?.Node.Kind == UiKind.Panel) Select(selected);
        }

        internal Control MenuBar()
        {
            var menu = new Menu { Background = Ink("303030"), FontSize = 12 };
            void Group(string title, params (string Label, Action Run)[] items)
            {
                var group = new MenuItem { Header = title, Padding = new Thickness(8, 1), FontSize = 12 };
                foreach (var (label, run) in items)
                {
                    var item = new MenuItem { Header = label };
                    item.Click += (_, _) => run();
                    group.Items.Add(item);
                }
                menu.Items.Add(group);
            }
            Group("文件", ("保存布局    Ctrl+S", Save), ("重载布局", Reload), ("退出", Window.Close));
            Action Edit(Action command) => () => { if (!interactive) command(); };
            Group("编辑", ("撤销    Ctrl+Z", Edit(() => History(undo, redo))), ("重做    Ctrl+Y", Edit(() => History(redo, undo))),
                ("复制    Ctrl+D", Edit(Duplicate)), ("删除    Delete", Edit(Delete)));
            Group("窗口", ("场景", () => Window.ShowView(false)), ("游戏", () => Window.ShowView(true)));
            return menu;
        }

        internal async Task<bool> CanLeave() => !Dirty || (!confirming && await Confirm(true));

        internal bool ReadyToPlay()
        {
            if (Window.Designing) stage.Focus();
            if (!Dirty) return true;
            Notify("有未保存的 UI 修改。请先按 Ctrl+S 保存，或重载后再试玩。", true);
            return false;
        }

        async void Reload()
        {
            try
            {
                if (Dirty && !await Confirm(false)) return;
                var next = ReadDisk();
                document = full = saved = UiDocument.Load(root, activeFile) ?? new();
                disk = next;
                editing = null;
                undo.Clear(); redo.Clear(); collapsed.Clear();
                selected = document.Panels.FirstOrDefault()?.Id;
                if (interactive) TogglePreview();
                else Refresh();
                Notify("已重新加载布局");
            }
            catch (Exception ex) { Notify(ex.GetBaseException().Message, true); }
        }

        internal async Task VerifyAssets(Action<string> shot)
        {
            OpenLayout("Guide.ui.json");
            await Task.Delay(260);
            if (canvas.ControlFor("routes") is not ScrollViewer || canvas.ControlFor("banner") == null)
                throw new Exception("Secondary layout did not load");
            shot("assets-design");
            Select("guideTitle");
            var entry = Current()!.Value;
            Edit(entry, Styled(entry.Node) with { FontSize = 21 }, false);
            if (layout!.Find<UI.Label>("secondary")?.FontSize != 21) throw new Exception("Style propagation");
            History(undo, redo);
            if (Dirty) throw new Exception("Style undo");
            OpenLayout(UiDocument.FileName);
            await Task.Delay(160);
        }

        internal async Task VerifyPlacement()
        {
            var original = document;
            ComboBox Field(string name) => properties.GetVisualDescendants().OfType<ComboBox>()
                .Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == name);
            Field("显示方式").SelectedIndex = 0;
            await Task.Delay(100);
            if (Current()?.Node.WorldTarget != null) throw new Exception("Screen mode failed");
            Field("显示方式").SelectedIndex = 1;
            await Task.Delay(100);
            Field("跟随对象").SelectedIndex = 1;
            if (Current()?.Node.WorldTarget != Window.view.Scene.Items[1].Id) throw new Exception("Target selection failed");
            for (int i = 0; i < 3; i++) History(undo, redo);
            if (!ReferenceEquals(document, original) || Dirty) throw new Exception("World UI undo failed");
            await Task.Delay(160);
        }

        internal async Task Verify(string dir)
        {
            if (disk != null) throw new Exception("The designer test requires a clean temporary project.");
            Example();
            var draft = document;
            Window.SetDesigning(false);
            Window.OpenUIDesigner();
            if (!ReferenceEquals(draft, document) || !Dirty || ReadyToPlay()) throw new Exception("UI draft lost");
            MakeTemplate(document.Panels[0]);
            var source = full.Templates.Single();
            AddInstance(source);
            var instance = selected!;
            SwitchTemplate(source.Id);
            Select("objective");
            Edit(Current()!.Value, Current()!.Value.Node with { Text = "模板同步" }, false);
            SwitchTemplate(null);
            if (layout!.Find<UI.Label>("mission/objective")?.Text != "模板同步" ||
                layout.Find<UI.Label>($"{instance}/objective")?.Text != "模板同步")
                throw new Exception("Template propagation failed");
            for (int i = 0; i < 3; i++) History(undo, redo);
            if (!ReferenceEquals(full, draft) || editing != null) throw new Exception("Template undo failed");
            await VerifyTreeDrag();
            Add(UiKind.Label);
            Duplicate(); Reorder(-1); Delete();
            History(undo,redo); History(redo,undo);
            Delete();
            Select("settings");
            await Task.Delay(220);
            // Route a real pointer sequence through the scaled Viewbox and the canvas hit test.
            using var pointer = new Pointer(71, PointerType.Mouse, true);
            var held = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
            var bounds = canvas.ElementBounds("settings") ?? throw new Exception("Missing settings panel");
            var start = bounds.TopLeft + new Point(10, 10);
            var a = canvas.TranslatePoint(start, Window)!.Value;
            var b = canvas.TranslatePoint(start + new Point(36, 0), Window)!.Value;
            canvas.RaiseEvent(new PointerPressedEventArgs(canvas, pointer, Window, a, 0, held, KeyModifiers.None, 1));
            canvas.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, canvas, pointer, Window, b, 0, held, KeyModifiers.None));
            canvas.RaiseEvent(new PointerReleasedEventArgs(canvas, pointer, Window, b, 0, new(), KeyModifiers.None, MouseButton.Left));
            if (document.Panels.Last().X != 36) throw new Exception("Scaled panel drag failed");
            await Task.Delay(300);
            await VerifyHandles();
            if (canvas.ElementBounds("apply") is not { } r || canvas.HitElement(r.Center)?.Id != "apply")
                throw new Exception("UI designer hit test failed");
            TogglePreview();
            if (canvas.ControlFor("volume") is not Slider slider) throw new Exception("Slider missing");
            foreach (var index in new[] { 0, 2, 4 })
            {
                resolution.SelectedIndex = index;
                await Task.Delay(85);
                var button = (Button)canvas.ControlFor("apply")!;
                var caption = button.GetVisualDescendants().OfType<TextBlock>().Single(t => Equals(t.Text, button.Content));
                var center = caption.TranslatePoint(new Rect(caption.Bounds.Size).Center, button);
                if (center is not { } c || caption.Bounds.Height <= 0 ||
                    Math.Abs(c.Y - button.Bounds.Height / 2) > 1 || Math.Abs(c.X - button.Bounds.Width / 2) > 1)
                    throw new Exception($"Off-center button caption at {index}: {center} / {button.Bounds.Size}");
                foreach (var value in new[] { 0, 50, 100 })
                {
                    slider.Value = value;
                    await Task.Delay(85);
                    var thumb = slider.GetVisualDescendants().OfType<Thumb>().Single(t => t.IsEffectivelyVisible);
                    var origin = thumb.TranslatePoint(default, slider) ?? throw new Exception("Detached slider thumb");
                    if (thumb.Bounds.Height <= 0 || origin.Y < 0 || origin.Y + thumb.Bounds.Height > slider.Bounds.Height + .01)
                        throw new Exception($"Clipped slider thumb at {index}, {value}: {origin} {thumb.Bounds} / {slider.Bounds}");
                }
            }
            resolution.SelectedIndex = 0;
            slider.Value = 84;
            TogglePreview();
            if (layout?.Find<UI.Slider>("volume")?.Value != 72) throw new Exception("Preview was not reset");
            Save();
            if (Dirty || UiDocument.Load(root)?.Panels.Last().X != 36) throw new Exception(status.Text);
            Reload();
            Select("settings");
            if (Current()?.Node.X != 36) throw new Exception("Designer reload lost the panel offset");
            Notify("已保存    ·    UI.layout.json");
            await Task.Delay(260);
            using var shot = new RenderTargetBitmap(new PixelSize((int)Window.Bounds.Width, (int)Window.Bounds.Height));
            shot.Render(Window);
            shot.Save(Path.Combine(dir,"ui-designer.png"), new PngBitmapEncoderOptions());
        }
    }
}
