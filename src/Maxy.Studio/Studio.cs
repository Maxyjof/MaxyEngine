using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Input;
using Avalonia.Threading;
using CubeRun;
using Maxy.Physics3D;
using System.Diagnostics;
using System.Numerics;

namespace Maxy.Studio;

sealed partial class Studio : Window
{
    const string Mint = "90ABFF", White = "E9EBF3", Gray = "A4AAB9", PanelColor = "20222A", Dark = "14151B", Blue = "526DE5", Inset = "181A21";
    static SolidColorBrush Ink(string hex) => new(Color.Parse("#" + hex));
    static TextBlock Label(string text, string color = White, double size = 13, bool bold = false) => new()
    {
        Text = text,
        Foreground = Ink(color),
        FontSize = size,
        FontWeight = bold ? FontWeight.Bold : FontWeight.Normal,
        VerticalAlignment = VerticalAlignment.Center
    };
    static StackPanel Row(double gap = 8) => new() { Orientation = Orientation.Horizontal, Spacing = gap, VerticalAlignment = VerticalAlignment.Center };
    static Border Box(Control child, string color = PanelColor, double pad = 12, double radius = 0) => new()
    {
        Child = child,
        Background = Ink(color),
        Padding = new Thickness(pad),
        CornerRadius = new CornerRadius(radius)
    };
    static Button Btn(string text, Action action, bool accent = false)
    {
        var b = new Button
        {
            Content = text,
            Background = Ink(accent ? Blue : "30333F"),
            Foreground = Ink(White),
            Padding = new Thickness(10, 5),
            FontSize = 12,
            CornerRadius = new CornerRadius(4),
            Focusable = false,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        b.Click += (_, _) => action();
        return b;
    }
    static void Put(Grid g, Control c, int col, int row = 0) { Grid.SetColumn(c, col); Grid.SetRow(c, row); g.Children.Add(c); }
    static Grid Columns(string columns, params Control[] controls)
    {
        var g = new Grid { ColumnDefinitions = new(columns) };
        for (int i = 0; i < controls.Length; i++) Put(g, controls[i], i);
        return g;
    }
    static Control VectorIcon(string data, string color = Gray, double size = 16) => new Avalonia.Controls.Shapes.Path
    {
        Data = Geometry.Parse(data),
        Stroke = Ink(color),
        StrokeThickness = 1.5,
        Width = size,
        Height = size,
        Stretch = Stretch.Uniform,
        VerticalAlignment = VerticalAlignment.Center
    };
    const string Cube = "M1 5 L9 1 17 5 17 14 9 18 1 14 Z M1 5 L9 9 17 5 M9 9 V18";
    static string Glyph(string kind) => kind switch
    {
        "Gem" => "M9 0 L16 7 9 18 2 7 Z M2 7 H16 M9 0 V18",
        "Pine" => "M9 1 L3 9 H6 L1 15 H17 L12 9 H15 Z M9 15 V19",
        "Goal" => "M2 17 V8 A7 7 0 0 1 16 8 V17 Z M6 17 V8 A3 3 0 0 1 12 8 V17",
        "Player" => "M1 5 H17 V15 H1 Z M9 1 V5 M6 8 V12 M12 8 V12",
        "Wall" => "M1 1 H17 V4 H1 Z M4 4 V15 H14 V4 M1 15 H17 V18 H1 Z",
        _ => Cube
    };
    static string Tint(string kind) => kind switch { "Gem" => "FFBE5A", "Pine" => "69D4A5", "Goal" => "C29AFC", "Player" => "7CCCFB", _ => "ACBBD2" };
    static StackPanel Pair(Control a, Control b, double gap = 8)
    {
        var r = Row(gap); r.Children.Add(a); r.Children.Add(b); return r;
    }
    static Button ActionButton(string name, string icon, Action action)
    {
        var b = Btn("", action);
        b.Content = Pair(VectorIcon(icon, White, 14), Label(name, White, 12));
        b.Background = Brushes.Transparent; return b;
    }

    readonly PhysicsHost host = new();
    readonly Viewport view;
    readonly StackPanel list = new() { Spacing = 2 }, inspector = new() { Spacing = 12 };
    readonly TextBlock status = Label("就绪", Gray, 12);
    readonly TextBlock hud = Label("", White, 15, true), hint = Label("", White, 13);
    readonly TextBlock banner = Label("", Mint, 23, true);
    readonly Button play, pause, stop, undo, redo, save, export;
    readonly HashSet<Key> keys = [];
    readonly Stack<Scene> history = new(), future = new();
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly TextBox search = new() { PlaceholderText = "搜索对象", FontSize = 12, MinHeight = 29, Height = 29, Padding = new Thickness(9, 4), Background = Ink(Inset), BorderThickness = new Thickness(0) };
    readonly Dictionary<string, WriteableBitmap> thumbnails = [];
    readonly StackPanel tools = Row(3), library = Row(8);
    readonly TextBlock count = Label("", Gray, 12);
    Border win = null!, score = null!, tips = null!;
    Scene? beforeDrag;
    Scene saved;
    bool paused;
    double last, accum;
    readonly bool player = Program.Standalone;
    (float yaw, float pitch, float distance, Vector3 target) camera;
    public Studio(Scene scene)
    {
        saved = scene;
        FontFamily = new FontFamily("Microsoft YaHei UI");
        Title = player ? "Cube Run  /  Maxy" : "Maxy Engine   0.2";
        Width = player ? 1100 : 1540; Height = player ? 760 : 940; MinWidth = player ? 660 : 1120; MinHeight = player ? 550 : 720;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Ink(Dark);
        view = new() { Focusable = true, Scene = scene, Select = Select, Move = Drag };
        var screen = new Grid();
        screen.Children.Add(view);
        Border Overlay(Control c, VerticalAlignment v)
        {
            var b = Box(c, "ED191C27", 12, 7);
            b.HorizontalAlignment = HorizontalAlignment.Center; b.VerticalAlignment = v; b.Margin = new Thickness(14);
            b.IsHitTestVisible = false; screen.Children.Add(b); return b;
        }
        score = Overlay(hud, VerticalAlignment.Top);
        tips = Overlay(hint, VerticalAlignment.Bottom);
        win = Overlay(banner, VerticalAlignment.Center);
        play = Btn("▶  运行", Start, true); play.Width = 90;
        pause = Btn("Ⅱ", Pause); stop = Btn("■", Stop);
        undo = Btn("↶", () => Restore(history, future)); redo = Btn("↷", () => Restore(future, history));
        foreach (var b in new[] { undo, redo, pause, stop }) { b.Width = 36; b.FontSize = 16; b.Height = 31; }
        ToolTip.SetTip(undo, "撤销   Ctrl+Z"); ToolTip.SetTip(redo, "重做   Ctrl+Y");
        ToolTip.SetTip(stop, "停止   Esc"); ToolTip.SetTip(pause, "暂停 / 继续   Space");
        save = ActionButton("保存", "M2 1 H13 L17 5 V17 H2 Z M6 1 V7 H13 V1 M6 17 V11 H13 V17", Save);
        export = ActionButton("打包游戏", "M1 6 L9 10 17 6 M9 10 V18 M1 6 V14 L9 18 17 14 V6 L9 2 Z", Export);
        export.Background = Ink("343B54");
        if (player) Content = screen;
        else
        {
            foreach (var kind in new[] { "Gem", "Wall", "Pine", "Rock", "Cube", "Player", "Goal" }) thumbnails[kind] = view.Preview(kind);
            Content = Workspace(screen);
        }
        Select(Array.FindIndex(scene.Items, i => i.Name == "Sunstone 02"));
        if (player) Start();
        Deactivated += (_, _) => { keys.Clear(); if (view.Game is { Won: false }) paused = true; Sync(); };
        KeyDown += (_, e) =>
        {
            if (e.Source is TextBox && view.Game == null && e.Key != Key.F5)
            {
                if (e.Key == Key.Escape) view.Focus();
                return;
            }
            if (!keys.Add(e.Key)) return;
            if (view.Game != null)
            {
                if (e.Key == Key.R) Start();
                if (e.Key == Key.Escape) Stop();
                if (e.Key == Key.Space) Pause();
            }
            else if (e.Key == Key.F5) Start();
            else if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
            {
                if (e.Key == Key.S) Save();
                if (e.Key == Key.Z) Restore(history, future);
                if (e.Key == Key.Y) Restore(future, history);
                if (e.Key == Key.D) Duplicate();
            }
            else
            {
                if (e.Key == Key.Delete) Remove();
                if (e.Key == Key.F) view.FrameSelection();
                if (e.Key == Key.W) SetTool("移动");
                if (e.Key == Key.E) SetTool("旋转");
                if (e.Key == Key.R) SetTool("缩放");
            }
        };
        KeyUp += (_, e) => keys.Remove(e.Key);
        Closed += (_, _) => { timer.Stop(); view.Game?.Dispose(); view.Dispose(); host.Dispose(); foreach (var bmp in thumbnails.Values) bmp.Dispose(); };
        timer.Tick += (_, _) => Frame();
        Opened += (_, _) => { timer.Start(); if (Program.Args.Contains("--verify")) Verify(); };
    }

    Control Workspace(Grid screen)
    {
        var root = new Grid { RowDefinitions = new("52,*,28") };
        var brand = Row(12);
        var logo = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse("M0 24 L6 1 L14 13 L23 1 L29 24 H22 L20 14 L14 23 L8 14 L6 24 Z"), Fill = Ink("91A4FF"), Width = 29, Height = 24 };
        brand.Children.Add(logo); brand.Children.Add(Label("Maxy", White, 19, true));
        brand.Children.Add(Label(" / ", Gray, 14)); brand.Children.Add(Label("Cube Run", White, 14, true));
        brand.Children.Add(Label(" /   Main.scene", Gray));
        var transport = Row(4); transport.Children.Add(play); transport.Children.Add(pause); transport.Children.Add(stop);
        var actions = Row(6); actions.HorizontalAlignment = HorizontalAlignment.Right;
        foreach (var b in new[] { undo, redo, save, export }) actions.Children.Add(b);
        Put(root, Box(Columns("*,Auto,*", brand, transport, actions), "242630", 9), 0);
        var main = new Grid { ColumnDefinitions = new("225,*,280"), Margin = new Thickness(0, 2) };
        var left = new Grid { RowDefinitions = new("35,39,*,42") };
        Put(left, Columns("*,Auto", Label("场景层级", White, 14, true), count), 0);
        search.TextChanged += (_, _) => Tree();
        Put(left, search, 0, 1); Put(left, new ScrollViewer { Content = list }, 0, 2);
        Put(left, Columns("*,6,*", Btn("复制", Duplicate), new Border(), Btn("删除", Remove)), 0, 3);
        Put(main, Box(left, PanelColor, 10), 0);
        var mid = new Grid { RowDefinitions = new("42,*,Auto"), Margin = new Thickness(2, 0) };
        var tabs = Pair(VectorIcon(Cube, Mint, 16), Label("场景", White, 13, true));
        var cameraBar = Row(3);
        cameraBar.Children.Add(Btn("网格", () => { if (view.Game == null) view.GridVisible = !view.GridVisible; }));
        cameraBar.Children.Add(Btn("聚焦", () => { if (view.Game == null) view.FrameSelection(); })); cameraBar.Children.Add(Btn("复位", () => { if (view.Game == null) view.Reset(); else view.PlayCamera(); }));
        tools.HorizontalAlignment = HorizontalAlignment.Center;
        Put(mid, Box(Columns("Auto,*,Auto", tabs, tools, cameraBar), PanelColor, 6), 0);
        SetTool("移动");
        Put(mid, screen, 0, 1);
        var shelf = new Grid { RowDefinitions = new("38,108"), Margin = new Thickness(0, 2, 0, 0) };
        var assetHeader = Row(14);
        assetHeader.Children.Add(Label("项目资源", White, 13, true));
        assetHeader.Children.Add(Label("Cube Run    /    预制体", Gray, 12));
        var folder = ActionButton("打开目录", "M1 4 H7 L9 6 H17 V16 H1 Z", () => Open(Program.Root));
        var load = Btn("重载场景", Reload);
        Put(shelf, Columns("*,Auto,Auto", assetHeader, folder, load), 0);
        foreach (var (kind, title) in new[] { ("Gem", "晶体"), ("Wall", "遗迹柱"), ("Pine", "雪松"), ("Rock", "岩石"), ("Cube", "方块") })
        {
            var tile = Btn("", () => Add(kind));
            var body = new StackPanel { Spacing = 3 };
            body.Children.Add(new Image { Source = thumbnails[kind], Width = 65, Height = 65 });
            body.Children.Add(Label("+   " + title, White, 12));
            tile.Content = body; tile.Width = 94; tile.Height = 96; tile.Background = Ink("282B36");
            ToolTip.SetTip(tile, "单击添加到场景"); library.Children.Add(tile);
        }
        Put(shelf, new ScrollViewer { Content = library, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled }, 0, 1);
        var shelfBox = Box(shelf, PanelColor, 0); shelfBox.Padding = new Thickness(12, 2, 12, 8);
        Put(mid, shelfBox, 0, 2);
        Put(main, mid, 1);
        Put(main, Box(new ScrollViewer { Content = inspector }, PanelColor, 13), 2);
        Put(root, main, 0, 1);
        status.Text = "右键环绕   ·   中键平移   ·   滚轮缩放   ·   F 聚焦";
        var footer = Columns("*,Auto", Pair(Label("●", "67E1BA", 10), status), Label($"Stride   /   D3D11      ·      {view.Adapter}      ·      Maxy  0.2", Gray, 11));
        Put(root, Box(footer, "242630", 5), 0, 2);
        return root;
    }
    void SetTool(string name)
    {
        view.Tool = name;
        tools.Children.Clear();
        foreach (var (id, key) in new[] { ("移动", "W"), ("旋转", "E"), ("缩放", "R") })
        {
            var b = Btn(id + "   " + key, () => SetTool(id), name == id);
            if (id != name) b.Background = Brushes.Transparent;
            tools.Children.Add(b);
        }
    }

    void Reload()
    {
        if (view.Game != null) { status.Text = "请先停止试玩"; return; }
        try
        {
            var sceneOnDisk = Scene.Load(Program.FilePath);
            Commit(sceneOnDisk); saved = sceneOnDisk; Sync();
            status.Text = "已重载 Main.scene    ·    Ctrl + Z 可撤销";
        }
        catch (Exception ex) { status.Text = ex.Message; }
    }
    readonly HashSet<string> folded = [];
    void Tree()
    {
        list.Children.Clear();
        count.Text = $"{view.Scene.Items.Length} 对象";
        string Group(Item a) => a.Kind switch { "Gem" => "收集物", "Wall" => "遗迹", "Player" or "Goal" => "游戏对象", _ => "自然与装饰" };
        foreach (var group in view.Scene.Items.Select((item, i) => (item, i)).GroupBy(pair => Group(pair.item)))
        {
            var matches = group.Where(pair => pair.item.Name.Contains(search.Text ?? "", StringComparison.OrdinalIgnoreCase)).ToArray();
            if (matches.Length == 0) continue;
            bool hidden = folded.Contains(group.Key) && string.IsNullOrEmpty(search.Text);
            var header = Btn("", () => { if (!folded.Add(group.Key)) folded.Remove(group.Key); Tree(); });
            header.Content = Pair(VectorIcon(hidden ? "M3 1 L9 7 3 13" : "M1 3 L7 9 13 3", Gray, 10), Label(group.Key + "    " + matches.Length, Gray, 12, true));
            header.Background = Brushes.Transparent; header.HorizontalAlignment = HorizontalAlignment.Stretch;
            header.HorizontalContentAlignment = HorizontalAlignment.Left;
            header.Padding = new Thickness(5, 6, 0, 4); list.Children.Add(header);
            if (hidden) continue;
            foreach (var (item, i) in matches)
            {
                var b = Btn("", () => Select(i));
                b.Content = Pair(VectorIcon(Glyph(item.Kind), Tint(item.Kind), 15), Label(item.Name, i == view.Selected ? "FFFFFF" : "C8CDDA", 13), 10);
                b.HorizontalAlignment = HorizontalAlignment.Stretch; b.HorizontalContentAlignment = HorizontalAlignment.Left;
                b.Padding = new Thickness(21, 4, 0, 4); b.Height = 29;
                b.Background = Ink(i == view.Selected ? "394B85" : PanelColor);
                b.DoubleTapped += (_, _) => { Select(i); view.FrameSelection(); };
                list.Children.Add(b);
            }
        }
    }

    void Select(int index)
    {
        view.Focus();
        view.Selected = Math.Clamp(index, 0, view.Scene.Items.Length - 1);
        if (player) { Sync(); return; }
        Tree();
        inspector.Children.Clear();
        var obj = view.Scene.Items[view.Selected];
        var movable = obj.Kind is "Rock" or "Cube" or "Pine";
        var part = inspector.Children;
        void Section(string title)
        {
            part.Add(new Border { Background = Ink("343743"), Height = 1, Margin = new Thickness(0, 3) });
            part.Add(Pair(VectorIcon("M1 3 L7 9 13 3", Gray, 11), Label(title, White, 13, true)));
        }
        part.Add(Label("属性检查器", White, 14, true));
        var nameBox = new StackPanel { Spacing = 4 };
        nameBox.Children.Add(Label(obj.Name, White, 16, true)); nameBox.Children.Add(Label(obj.Kind, Gray, 12));
        part.Add(Pair(Box(new Image { Source = thumbnails[obj.Kind], Width = 48, Height = 48 }, "282B36", 3, 6), nameBox, 12));
        Section("变换    Transform");
        void Field(string title, string axis, string color, float value, Action<float> apply)
        {
            var tb = new TextBox
            {
                Text = value.ToString("0.00"),
                FontSize = 13,
                MinHeight = 27,
                Height = 28,
                Background = Ink(Inset),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(8, 3),
                HorizontalContentAlignment = HorizontalAlignment.Left
            };
            void Apply()
            {
                if (float.TryParse(tb.Text, out float v) && float.IsFinite(v) && v != value) apply(v);
                else tb.Text = value.ToString("0.00");
            }
            tb.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Apply(); view.Focus(); } };
            tb.LostFocus += (_, _) => { tb.Text = value.ToString("0.00"); };
            ToolTip.SetTip(tb, "输入数值后按 Enter 确认");
            var minus = Btn("−", () => apply(value - Step(axis, title))); var plus = Btn("+", () => apply(value + Step(axis, title)));
            minus.Width = plus.Width = 29; minus.Padding = plus.Padding = new Thickness(2);
            part.Add(Columns("61,19,*,4,31,29", Label(title, Gray, 12), Label(axis, color, 12, true), tb, new Border(), minus, plus));
        }
        Field("位置", "X", "FA7E87", obj.X, x => Change(obj with { X = Math.Clamp(x, -6.4f, 6.4f) }));
        if (movable) Field("", "Y", "7BE5AE", obj.Y, y => Change(obj with { Y = Math.Clamp(y, 0, 4) }));
        Field("", "Z", "78ABFF", obj.Z, z => Change(obj with { Z = Math.Clamp(z, -4.4f, 4.4f) }));
        Field("旋转", "Y", "7BE5AE", obj.Yaw, y => Change(obj with { Yaw = y % 360 }));
        if (obj.Kind != "Player") Field("缩放", "S", Gray, obj.Scale, v => Change(obj with { Scale = Math.Clamp(v, .5f, 2) }));
        Section("组件    Components");
        string info = obj.Kind switch
        {
            "Player" => "Jolt  /  动态刚体",
            "Wall" => "Jolt  /  静态刚体",
            "Gem" => "晶体收集器",
            "Goal" => "传送门",
            "Pine" => "雪松网格",
            "Rock" => "岩石网格",
            _ => "立方体网格"
        };
        part.Add(Pair(VectorIcon(Glyph(obj.Kind), Tint(obj.Kind)), Label(info)));
        if (obj.Kind == "Player") Field("移速", "V", Gray, view.Scene.Speed, v => Commit(view.Scene with { Speed = Math.Clamp(v, 1, 12) }));
        else part.Add(Label(obj.Kind switch { "Gem" => "触发半径     0.70 m", "Goal" => $"解锁条件     收集 {view.Scene.Total} 枚晶体", "Wall" => "盒碰撞体     " + (obj.Scale * 1.14).ToString("F2") + " m", _ => "装饰物     无碰撞" }, Gray, 12));
        if (movable || obj.Kind == "Gem")
        {
            Section("脚本    C#");
            foreach (string script in ScriptCatalog.Names)
            {
                bool attached = obj.Script == script;
                var b = Btn("", () => Change(obj with { Script = attached ? "" : script }));
                b.Content = Columns("*,Auto", Label(script + ".cs", attached ? Mint : Gray), Label(attached ? "移除" : "挂载", attached ? Mint : Gray, 12));
                b.Background = Ink(attached ? "303D64" : Inset); b.HorizontalAlignment = HorizontalAlignment.Stretch;
                b.HorizontalContentAlignment = HorizontalAlignment.Stretch; part.Add(b);
            }
            part.Add(Label("运行时执行   ·   单个脚本槽", Gray, 11));
        }
        Sync();
    }
    static float Step(string axis, string title) => title == "旋转" ? 15 : axis switch { "S" => .1f, "Y" => .25f, "V" => .5f, _ => .25f };
    void Duplicate()
    {
        var obj = view.Scene.Items[view.Selected];
        Add(obj.Kind, obj);
    }
    void Add(string kind, Item? template = null)
    {
        if (view.Game != null) return;
        if (kind is "Player" or "Goal" || view.Scene.Items.Length >= 64) { status.Text = "玩家和传送门必须唯一，场景最多 64 个对象"; return; }
        var items = view.Scene.Items;
        int n = 1;
        while (items.Any(i => i.Name == $"{kind} {n:00}")) n++;
        var item = (template ?? new Item(kind, kind, 0, 0)) with { Name = $"{kind} {n:00}" };
        foreach (var p in Enumerable.Range(-4, 9).SelectMany(z => Enumerable.Range(-6, 13).Select(x => new Vector2(x, z))).OrderBy(p => p.LengthSquared()))
        {
            if (items.Any(i => Vector2.Distance(i.Position, p) < 1.55f * Math.Max(item.Scale, i.Scale))) continue;
            search.Text = "";
            Commit(view.Scene with { Items = [.. items, item with { X = p.X, Z = p.Y }] });
            Select(items.Length); return;
        }
        status.Text = "找不到空位，请先移动已有对象";
    }
    void Remove()
    {
        if (view.Game != null) return;
        var item = view.Scene.Items[view.Selected];
        if (item.Kind is "Player" or "Goal" || item.Kind == "Gem" && view.Scene.Total == 1) { status.Text = "请至少保留一个玩家、晶体和出口"; return; }
        Commit(view.Scene with { Items = view.Scene.Items.Where(i => i != item).ToArray() });
    }

    Scene Replace(Item item)
    {
        var items = view.Scene.Items.ToArray(); items[view.Selected] = item;
        return view.Scene with { Items = items };
    }
    void Change(Item item) { if (item != view.Scene.Items[view.Selected]) Commit(Replace(item)); }
    void Drag(Item v, bool end)
    {
        beforeDrag ??= view.Scene;
        if (!end)
        {

            view.Scene = Replace(v);
            status.Text = $"{v.Name}    /    X {v.X:F2}    Y {v.Y:F2}    Z {v.Z:F2}    /    {v.Yaw:F0}°   × {v.Scale:F2}";
            return;
        }
        var next = view.Scene; view.Scene = beforeDrag; beforeDrag = null;
        if (!next.Items.SequenceEqual(view.Scene.Items)) Commit(next);
    }
    void Commit(Scene next)
    {
        if (view.Game != null) return;
        history.Push(view.Scene); future.Clear(); view.Scene = next;
        status.Text = "场景已修改    ·    Ctrl + S 保存";
        Select(view.Selected);
    }
    void Restore(Stack<Scene> from, Stack<Scene> to)
    {
        if (view.Game != null || !from.TryPop(out var s)) return;
        to.Push(view.Scene); view.Scene = s; Select(view.Selected); status.Text = "已恢复场景";
    }
    void Save()
    {
        try { view.Scene.Save(Program.FilePath); saved = view.Scene; status.Text = "已保存 Main.scene"; Sync(); }
        catch (Exception ex) { status.Text = ex.Message; }
    }
    static void Open(string dir) => Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true });
    void Export()
    {
        try { var path = Program.Export(view.Scene); status.Text = "已打包   ·   " + Path.GetFileName(path); Open(path); }
        catch (Exception ex) { status.Text = ex.Message; }
    }
    void Start()
    {
        try
        {
            view.Scene.Validate();
            if (view.Game == null) camera = (view.Yaw, view.Pitch, view.Distance, view.Target);
            view.Game?.Dispose(); view.Game = null;

            view.Focus(); view.Game = new Run(host, view.Scene);
            view.PlayCamera();
            paused = false; accum = 0; last = clock.Elapsed.TotalSeconds;
            status.Text = "运行中    ·    试玩不会改写场景"; Sync();
        }
        catch (Exception e) { status.Text = e.Message; }
    }
    void Stop()
    {
        if (player) { Close(); return; }
        view.Game?.Dispose(); view.Game = null; (view.Yaw, view.Pitch, view.Distance, view.Target) = camera; paused = false; keys.Clear();
        status.Text = "已停止    ·    编辑场景已恢复"; Sync();
    }
    void Pause()
    {
        if (view.Game is not { Won: false }) return;
        paused = !paused; Sync();
    }
    void Sync()
    {
        bool edit = view.Game == null;
        score.IsVisible = tips.IsVisible = !edit;
        foreach (var group in new Control[] { library, tools, search, list, inspector })
        {
            group.IsHitTestVisible = edit; group.Opacity = edit ? 1 : .64;
        }
        save.IsEnabled = export.IsEnabled = edit;
        undo.IsEnabled = edit && history.Count > 0; redo.IsEnabled = edit && future.Count > 0;
        pause.IsEnabled = stop.IsEnabled = !edit;
        play.Content = edit ? "▶   运行" : "↻   重开"; pause.Content = paused ? "▶" : "Ⅱ";
        if (!player) Title = "Maxy Engine    /    Cube Run    /    Main.scene" + (saved == view.Scene ? "" : "  *");
        hint.Text = edit ? "" : "WASD / 方向键   移动       空格   暂停       R   重开       Esc   " + (player ? "退出" : "停止");
    }
    void Frame()
    {
        double now = clock.Elapsed.TotalSeconds;
        double dt = Math.Min(.1, now - last); last = now;
        if (!paused) view.Time += dt;
        var game = view.Game;
        if (game != null && !paused && !game.Won)
        {
            int Down(Key a, Key b) => keys.Contains(a) || keys.Contains(b) ? 1 : 0;
            Vector2 dir = new(Down(Key.D, Key.Right) - Down(Key.A, Key.Left), Down(Key.S, Key.Down) - Down(Key.W, Key.Up));
            accum += dt;
            while (accum >= Run.StepSeconds) { game.Advance(dir); accum -= Run.StepSeconds; }
        }
        hud.Text = game == null ? "CUBE RUN     /     收集 3 枚晶体，抵达传送门" :
            $"◆  {game.Collected.Count} / {view.Scene.Total}      ·      {game.Seconds:0.0} s      ·      " + (game.Collected.Count == view.Scene.Total ? "出口已开启" : "收集金色晶体");
        win.IsVisible = paused || game?.Won == true;
        if (win.IsVisible) banner.Text = game?.Won == true ? $"通关！   {game.Seconds:0.00} 秒     /     R 再来一局" : "已暂停    /    空格继续";
        view.InvalidateVisual();
    }
    async void Verify()
    {
        await Task.Delay(650);
        void Snapshot(string name)
        {
            var size = new PixelSize((int)Bounds.Width, (int)Bounds.Height);
            using var bmp = new RenderTargetBitmap(size);
            bmp.Render(this); bmp.Save(Path.Combine(Program.Root, name + ".png"), new PngBitmapEncoderOptions());
        }
        if (!player)
        {
            Snapshot("editor");
            Select(0);
            Change(view.Scene.Items[0] with { X = -4 }); Restore(history, future);
            Add("Cube"); Remove(); Restore(history, future); Restore(history, future);
            Select(Array.FindIndex(view.Scene.Items, i => i.Kind == "Wall")); view.Yaw = -.48f; view.Pitch = .41f; view.Distance = 11; view.Target = new(-2, .7f, 0); view.GridVisible = true;
            await Task.Delay(350);
            Snapshot("detail"); view.GridVisible = false; view.Reset();
            if (view.Scene != saved) throw new Exception("Undo failed");
            Start();
        }
        paused = false; keys.Add(Key.W);
        await Task.Delay(700);
        keys.Clear(); Snapshot("game");
        if (view.Game == null || view.Game.Position.Y >= saved.Items.Single(i => i.Kind == "Player").Z - .1f) throw new Exception("Movement failed");
        if (!player)
        {
            Pause(); Stop(); if (view.Scene != saved) throw new Exception("Stop failed");
            if (Program.Args.Contains("--export")) Program.Export(view.Scene);
        }
        Close();
    }
}
