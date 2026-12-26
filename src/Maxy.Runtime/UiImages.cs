using System.Buffers.Binary;

namespace Maxy.Runtime;

public static class UiImages
{
    public static void Validate(UiNode node)
    {
        if (node.Kind != UiKind.Image)
        {
            if (node.ImagePath.Length != 0 || node.Slice != 0)
                throw new InvalidDataException("只有图片控件可指定 PNG 路径和九宫格。");
            return;
        }
        if (node.Slice is < 0 or > 2047) throw new InvalidDataException("九宫格宽度应为 0–2047。");
        // Empty image slots are valid while authoring.
        if (node.ImagePath.Length != 0) Parts(node.ImagePath);
    }

    static string[] Parts(string name)
    {
        var parts = name.Split('/');
        if (parts.Length < 2 || parts[0] != "UI" || !name.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
            parts.Any(p => p.Length == 0 || p.Trim() != p || p.EndsWith('.') ||
                p.IndexOfAny(['\\', ':', '*', '?', '"', '<', '>', '|']) >= 0 || p.Any(char.IsControl)))
            throw new InvalidDataException("请填写项目相对路径，例如 UI/icons/heart.png。");
        return parts;
    }

    static string Resolve(string root, string name, bool output)
    {
        string path = Path.GetFullPath(root);
        var parts = Parts(name);
        for (int i = 0; i < parts.Length; i++)
        {
            path = Path.Combine(path, parts[i]);
            if (output && i == parts.Length - 1) break; // CreateNew never overwrites the leaf.
            if (output) Directory.CreateDirectory(path);
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException($"UI 图片不能经过链接：{name}");
        }
        return path;
    }

    public static Stream Open(string root, string name, int slice)
    {
        var stream = File.OpenRead(Resolve(root, name, false));
        try
        {
            Span<byte> header = stackalloc byte[24];
            if (stream.Length is < 57 or > 16 * 1024 * 1024) throw new InvalidDataException("PNG 大小无效或超过 16 MiB。");
            stream.ReadExactly(header);
            int width = BinaryPrimitives.ReadInt32BigEndian(header[16..]);
            int height = BinaryPrimitives.ReadInt32BigEndian(header[20..]);
            ReadOnlySpan<byte> signature = [137,80,78,71,13,10,26,10,0,0,0,13,73,72,68,82];
            if (!header.StartsWith(signature) || width is < 1 or > 4096 || height is < 1 or > 4096)
                throw new InvalidDataException($"需要边长不超过 4096 的 PNG 图片：{name}");
            if (slice < 0 || slice > (Math.Min(width, height) - 1) / 2)
                throw new InvalidDataException($"九宫格边宽必须小于图片短边的一半：{name}");
            stream.Position = 0;
            return stream;
        }
        catch { stream.Dispose(); throw; }
    }

    internal static IEnumerable<(string Path, int Slice)> Assets(UiDocument document)
    {
        static IEnumerable<UiNode> Images(UiNode n)
        {
            if (n.Kind == UiKind.Image && n.ImagePath.Length > 0) yield return n;
            foreach (var child in n.Children.SelectMany(Images)) yield return child;
        }
        return document.Panels.Concat(document.Templates).SelectMany(Images)
            .GroupBy(n => n.ImagePath, StringComparer.OrdinalIgnoreCase)
            .Select(g => (g.Key, g.Max(n => n.Slice)));
    }

    public static void ValidateAssets(string root, UiDocument document)
    {
        foreach (var (path, slice) in Assets(document))
            using (Open(root, path, slice)) { }
    }

    public static void CopyAssets(string root, string output, UiDocument document)
    {
        foreach (var (path, slice) in Assets(document))
        {
            using var source = Open(root, path, slice);
            using var file = File.Open(Resolve(output, path, true), FileMode.CreateNew, FileAccess.Write);
            source.CopyTo(file);
        }
    }
}
