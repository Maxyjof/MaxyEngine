using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Maxy.Runtime;

namespace Maxy.Studio;

sealed partial class Studio
{
    static readonly Dictionary<string, (string Title, string Path)> Symbols = new(StringComparer.Ordinal)
    {
        ["Object"] = ("对象", Cube),
        ["Camera"] = ("相机", "M1 5H13V15H1Z M13 9L19 5V15L13 11"),
        ["Light"] = ("灯光", "M7 14V12 A6 6 0 1 1 13 12 V14Z M7 17H13 M9 19H11"),
        ["Audio"] = ("音频", "M1 7H5L10 3V17L5 13H1Z M13 7Q16 10 13 13 M16 4Q22 10 16 16"),
        ["Canvas"] = ("画布", "M1 3H19V17H1Z M1 7H19 M7 7V17"),
        ["Motion"] = ("移动", "M1 10H19 M6 5L1 10L6 15 M14 5L19 10L14 15"),
        ["Rotate"] = ("旋转", RefreshIcon),
        ["Star"] = ("星标", "M10 1L13 7L19 8L14.5 12.5L16 19L10 16L4 19L5.5 12.5L1 8L7 7Z"),
        ["Flag"] = ("旗帜", "M3 19V2L10 4L17 2V11L10 13L3 11"),
        ["Script"] = ("脚本", CodeIcon)
    };

    static string ComponentPath(ComponentIcon? icon)
    {
        if (icon is not { } value) return CodeIcon;
        if (value.Path.Length == 0) return Symbols.TryGetValue(value.Key, out var item) ? item.Path : CodeIcon;
        try
        {
            var b = Geometry.Parse(value.Path).Bounds;
            if (b.Width > 0 && b.Height > 0 && b.X >= 0 && b.Y >= 0 && b.Right <= 20 && b.Bottom <= 20)
                return value.Path;
        }
        catch (Exception) { /* An invalid extension glyph must not prevent inspection. */ }
        return CodeIcon;
    }

    string ComponentPath(string key) => ComponentPath(Playback.Icon(project.Module, key));

    string? LocalSnapshot(string path)
    {
        try
        {
            if (!path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase)) return null;
            var relative = Path.GetRelativePath(project.Root, Path.GetFullPath(path, project.Root));
            if (Path.IsPathRooted(relative) || relative.Split(Path.DirectorySeparatorChar).Contains("..")) return null;
            return relative.Replace('\\', '/');
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException) { return null; }
    }

    bool SourceExists(string path) => !Path.IsPathRooted(path) && LocalSnapshot(path) is { } local &&
        File.Exists(Path.Join(project.Root, local));

    (string Path, string Color, string Hint) ObjectStyle(Prefab prefab, Node? node, bool inactive)
    {
        string key = node?.EditorIcon ?? prefab.EditorIcon ?? "Object";
        var symbol = Symbols.GetValueOrDefault(key, Symbols["Object"]);
        string path = key.StartsWith("component:", StringComparison.Ordinal) ? ComponentPath(key[10..]) : symbol.Path;
        var hint = prefab.Title;
        string color = inactive ? "808080" : "CDCDCD";
        if (node?.SnapshotSource is { } source)
        {
            bool exists = SourceExists(source);
            color = !exists ? "F18A82" : inactive ? "637F9B" : "86BFFF";
            hint += (exists ? "  ·  快照来源  " : "  ·  来源文件已缺失  ") + source;
        }
        if (inactive) hint += "  ·  " + (node?.Inactive == true ? "已停用" : "父对象已停用");
        return (path, color, hint);
    }

    Control ObjectGlyph(Prefab prefab, Node? node = null, bool inactive = false, double size = 16)
    {
        var style = ObjectStyle(prefab, node, inactive);
        var icon = VectorIcon(style.Path, style.Color, size);
        Describe(icon, style.Hint);
        return icon;
    }

    ContextMenu IconMenu(Node node, Action<Node> change)
    {
        var menu = new ContextMenu();
        void Add(string? key, string title, string path)
        {
            var item = new MenuItem { Header = title, Icon = VectorIcon(path, key == node.EditorIcon ? "84BDFF" : "CDCDCD"),
                ToggleType = MenuItemToggleType.Radio, IsChecked = node.EditorIcon == key };
            item.Click += (_, _) => change(node with { EditorIcon = key });
            menu.Items.Add(item);
        }
        Add(null, "自动", Cube);
        menu.Items.Add(new Separator());
        foreach (var (key, symbol) in Symbols) Add(key, symbol.Title, symbol.Path);
        foreach (var component in node.Components.Keys)
            if (Playback.Icon(project.Module, component) != null)
                Add("component:" + component, Playback.Title(project.Module, component) + "  ·  组件", ComponentPath(component));
        if (node.SnapshotSource != null)
        {
            menu.Items.Add(new Separator());
            var clear = new MenuItem { Header = "清除快照来源标记", Icon = VectorIcon(RefreshIcon) };
            clear.Click += (_, _) => change(node with { SnapshotSource = null });
            menu.Items.Add(clear);
        }
        return menu;
    }
}
