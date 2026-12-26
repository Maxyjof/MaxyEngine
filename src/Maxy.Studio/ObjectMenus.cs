using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Maxy.Runtime;
using System.Numerics;

namespace Maxy.Studio;

sealed partial class Studio
{
    const string AddNodeIcon = "M10 2V18 M2 10H18";
    const string CopyNodeIcon = "M1 14V1H14 M6 6H19V19H6Z";
    const string PasteNodeIcon = "M5 4H2V19H18V4H15 M6 2H14V6H6Z M6 10H14 M6 14H12";
    const string DeleteNodeIcon = "M2 5H18 M7 5V2H13V5 M4 5L5 18H15L16 5 M8 8V15 M12 8V15";
    const string RenameNodeIcon = "M2 18L3 13L15 1L19 5L7 17Z M12 4L16 8";
    const string ParentNodeIcon = "M2 1H8V7H2Z M5 7V14H12 M12 11H18V17H12Z";
    const string FoldNodeIcon = "M3 3L10 9L17 3 M3 17L10 11L17 17";
    const string UnfoldNodeIcon = "M3 8L10 2L17 8 M3 12L10 18L17 12";

    // Copy values only. A window never holds references into an unloaded game module.
    readonly record struct LocalPose(float X, float Y, float Z, float Pitch, float Yaw, float Roll,
        float Scale, float ScaleY, float ScaleZ)
    {
        public LocalPose(Node n) : this(n.X, n.Y, n.Z, n.Pitch, n.Yaw, n.Roll, n.Scale, n.ScaleY, n.ScaleZ) { }
        public bool Fits(Prefab p)
        {
            if (p.Grounded && (Y != 0 || Pitch != 0 || Roll != 0)) return false;
            if (p.FixedSize) return Scale == 1 && ScaleY == 1 && ScaleZ == 1;
            return Scale >= p.MinScale && Scale <= p.MaxScale && Scale * ScaleY >= p.MinScale &&
                Scale * ScaleY <= p.MaxScale && Scale * ScaleZ >= p.MinScale && Scale * ScaleZ <= p.MaxScale;
        }
        public Node Apply(Node n) => n with { X = this.X, Y = this.Y, Z = this.Z, Pitch = this.Pitch, Yaw = this.Yaw, Roll = this.Roll,
            Scale = this.Scale, ScaleY = this.ScaleY, ScaleZ = this.ScaleZ };
    }
    LocalPose? copiedPose;
    (string Type, Dictionary<string, float> Values, Dictionary<string, string> Typed)? copiedFields;

    static MenuItem NodeCommand(string caption, string icon, Action? execute, bool enabled = true, string? shortcut = null)
    {
        var item = new MenuItem { Header = caption, Icon = VectorIcon(icon, icon == DeleteNodeIcon ? "ED988D" : White, 14),
            FontSize = 12, IsEnabled = enabled, MinHeight = 24 };
        if (shortcut != null) item.InputGesture = KeyGesture.Parse(shortcut);
        if (execute != null) item.Click += (_, _) => { if (item.IsEnabled) execute(); };
        return item;
    }

    async void RenameSelection()
    {
        if (view.Game != null || view.Selection.Count != 1 || view.Selected < 0) return;
        var node = view.Scene.Items[view.Selected];
        var input = new TextBox { Text = node.Name, MaxLength = 72, Height = 30, FontSize = 13 };
        var dialog = new Window
        {
            Title = "重命名对象", WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = 352, SizeToContent = SizeToContent.Height, CanResize = false,
            Icon = Icon, FontFamily = FontFamily, Background = Ink(PanelColor), ShowInTaskbar = false
        };
        var accept = Btn("确定", () => dialog.Close(input.Text?.Trim()), true);
        input.TextChanged += (_, _) => accept.IsEnabled = !string.IsNullOrWhiteSpace(input.Text);
        var buttons = Row(5);
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        buttons.Children.Add(Btn("取消", () => dialog.Close()));
        buttons.Children.Add(accept);
        dialog.Content = new StackPanel { Margin = new(14), Spacing = 12, Children = { input, buttons } };
        dialog.Opened += (_, _) => { input.Focus(); input.SelectAll(); };
        dialog.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && accept.IsEnabled) dialog.Close(input.Text?.Trim());
            else if (e.Key == Key.Escape) dialog.Close();
        };
        var name = await dialog.ShowDialog<string?>(this);
        if (view.Game != null || string.IsNullOrWhiteSpace(name) || name == node.Name) return;
        var items = view.Scene.Items.ToArray();
        int index = Array.FindIndex(items, n => n.Id == node.Id);
        if (index < 0) return;
        items[index] = items[index] with { Name = name };
        Edit(view.Scene with { Items = items });
    }

    void PopulateNodeKinds(ItemCollection items, Guid? parent = null, Vector3? point = null)
    {
        foreach (var prefab in project.Module.Prefabs)
        {
            if (parent != null && prefab.RootOnly) continue;
            bool available = !prefab.Unique || !view.Scene.Items.Any(n => n.Kind == prefab.Kind);
            var entry = new MenuItem { Header = prefab.Title, Icon = ObjectGlyph(prefab),
                IsEnabled = view.Game == null && available, FontSize = 12 };
            if (!available) ToolTip.SetTip(entry, "场景中已存在该唯一对象");
            entry.Click += (_, _) =>
            {
                if (Locked() || !entry.IsEnabled) return;
                sceneFolded = false;
                if (point == null && parent == null) { Add(prefab); return; }
                var existing = view.Scene.Items;
                if (parent is Guid id)
                {
                    if (!existing.Any(n => n.Id == id)) return;
                    foldedNodes.Remove(id);
                }
                var pos = point ?? Vector3.Zero;
                var child = new Node(prefab.Title + " " + (existing.Count(n => n.Kind == prefab.Kind) + 1), prefab.Kind,
                    X: pos.X, Z: pos.Z) { Parent = parent };
                var next = view.Scene with { Items = [.. existing, child] };
                Tab(false);
                search.Text = "";
                Edit(next);
                if (view.Scene == next) Select([existing.Length], false);
            };
            items.Add(entry);
        }
    }

    void TransformCommands(ItemCollection entries, Node[] nodes, Func<bool> current)
    {
        entries.Add(NodeCommand("复制局部变换", CopyNodeIcon, () =>
        {
            if (current()) copiedPose = new(nodes[0]);
        }, nodes.Length == 1));
        var paste = copiedPose;
        bool fits = paste is { } p && nodes.All(n => project.Module.Prefabs.Any(def => def.Kind == n.Kind && p.Fits(def)));
        var command = NodeCommand("粘贴局部变换", PasteNodeIcon, () =>
        {
            if (current() && paste is { } value) EditSelection(value.Apply);
        }, fits);
        if (!fits) ToolTip.SetTip(command, paste == null ? "请先复制局部变换" : "复制的变换与目标对象限制不兼容");
        entries.Add(command);
    }

    ContextMenu ObjectMenu(bool objects, bool inScene = false, Vector3? point = null)
    {
        var menu = new ContextMenu { Placement = PlacementMode.Pointer };
        var scene = view.Scene;
        bool editing = view.Game == null;
        var chosen = view.Selection.Where(i => (uint)i < (uint)scene.Items.Length).ToArray();
        var nodes = chosen.Select(i => scene.Items[i]).ToArray();
        bool Current() => scene == view.Scene && editing == (view.Game == null) && view.Selection.SetEquals(chosen);
        var kinds = project.Module.Prefabs;
        if (objects && nodes.Length > 0)
        {
            bool single = nodes.Length == 1;
            var node = nodes[0];
            menu.Items.Add(NodeCommand("聚焦选中对象", FocusPath, () => { ShowView(false); view.FrameSelection(); }, true, "F"));
            menu.Items.Add(NodeCommand("重命名", RenameNodeIcon, RenameSelection, editing && single, "F2"));
            menu.Items.Add(NodeCommand("创建副本", CopyNodeIcon, Duplicate,
                editing && nodes.All(n => kinds.Any(p => p.Kind == n.Kind && !p.Unique)), "Ctrl+D"));
            menu.Items.Add(NodeCommand("删除", DeleteNodeIcon, Delete, editing, "Delete"));
            menu.Items.Add(new Separator());
            TransformCommands(menu.Items, nodes, Current);
            menu.Items.Add(new Separator());
            var child = NodeCommand("添加子对象", ParentNodeIcon, null, editing && single && kinds.Any(p => !p.RootOnly));
            if (child.IsEnabled) PopulateNodeKinds(child.Items, node.Id);
            menu.Items.Add(child);
            ParentCommands(menu.Items, nodes, Current);
            var catalog = Playback.Catalog(project.Module);
            var component = NodeCommand("添加组件", CodeIcon, null,
                editing && single && kinds.Any(p => p.Kind == node.Kind && p.Scriptable));
            if (component.IsEnabled)
            {
                if (CanAddNetwork(scene, node)) component.Items.Add(AddNetworkCommand(Current));
                foreach (var (type, defaults) in catalog.OrderBy(p => p.Key))
                {
                    if (node.Components.ContainsKey(type)) continue;
                    component.Items.Add(NodeCommand(Playback.Title(project.Module, type), ComponentPath(type), () =>
                    {
                        if (Current()) EditSelection(n => n with { Components = new(n.Components) { [type] = new(defaults) } });
                    }));
                }
                component.IsEnabled = component.Items.Count > 0;
            }
            menu.Items.Add(component);
            menu.Items.Add(NodeCommand("另存为预制体…", Cube, SavePrefab, editing && single));
        }
        else
        {
            if (inScene)
            {
                menu.Items.Add(NodeCommand("重置场景视角", HomeIcon, view.Reset));
                menu.Items.Add(NodeCommand(view.GridVisible ? "隐藏参考网格" : "显示参考网格", GridPath,
                    () => { SetSceneGrid(!view.GridVisible); view.InvalidateVisual(); }));
            }
            else
            {
                menu.Items.Add(NodeCommand("展开全部", UnfoldNodeIcon, () => { foldedNodes.Clear(); sceneFolded = false; Tree(); }));
                menu.Items.Add(NodeCommand("折叠全部", FoldNodeIcon, () => { sceneFolded = true; Tree(); }, string.IsNullOrWhiteSpace(search.Text)));
            }
            menu.Items.Add(new Separator());
            menu.Items.Add(NodeCommand("实例化预制体…", Cube, PickPrefab, editing));
        }
        var add = NodeCommand(point.HasValue ? "在此处创建（地面）" : "添加根对象", AddNodeIcon, null, editing);
        if (editing) PopulateNodeKinds(add.Items, point: point);
        menu.Items.Add(add);
        return menu;
    }
}
