namespace Maxy.Runtime;

public sealed record UiStyle(string Background = "#DF20242C", string Color = "#F1F4F8",
    double Radius = 6, double FontSize = 14, bool Bold = false)
{
    public required string Id { get; init; }
    public required UiKind Kind { get; init; }

    public static UiStyle Capture(string id, UiNode node) => new()
    {
        Id = id, Kind = node.Kind, Background = node.Background, Color = node.Color,
        Radius = node.Radius, FontSize = node.FontSize, Bold = node.Bold
    };

    public UiNode Apply(UiNode node) => Kind == UiKind.Label
        ? node with { Color = Color, FontSize = FontSize, Bold = Bold }
        : node with { Background = Background, Radius = Radius };
}

public sealed partial record UiDocument
{
    public UiStyle[] Styles { get; init => field = value ?? []; } = [];

    void ValidateStyles()
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in Styles)
        {
            static bool Color(string? v) => v is { Length: 7 or 9 } && v[0] == '#' &&
                v.AsSpan(1).IndexOfAnyExcept("0123456789ABCDEFabcdef") < 0;
            if (s == null || string.IsNullOrWhiteSpace(s.Id) || s.Id.Length > 128 || !names.Add(s.Id) ||
                s.Kind is not (UiKind.Panel or UiKind.Label) || !Color(s.Color) || !Color(s.Background) ||
                !(s.FontSize >= 6 && s.FontSize <= 512 && s.Radius >= 0 && s.Radius <= 4096))
                throw new InvalidDataException("共享样式重复、类型或参数无效。");
        }
    }

    internal const string LazySuffix = ".lazy.ui.json";
    public static bool IsLazy(string file) => file.EndsWith(LazySuffix, StringComparison.OrdinalIgnoreCase);

    public static string LayoutPath(string root, string file, bool create = false)
    {
        if (file == FileName) return Path.Combine(root, file);
        var suffix = IsLazy(file) ? LazySuffix : ".ui.json";
        if (!file.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) || file.Length <= suffix.Length || file.Length > 100 ||
            file[..^suffix.Length].Any(c => !(char.IsLetterOrDigit(c) || c is '-' or '_')))
            throw new InvalidDataException("布局文件名只能包含字母、数字、中文、下划线或短横线，并以 .ui.json 或 .lazy.ui.json 结尾。");
        var dir = Path.Combine(root, "UI");
        if (create) Directory.CreateDirectory(dir);
        if (Directory.Exists(dir) && (File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("UI 目录不能是链接。");
        return Path.Combine(dir, file);
    }

    public static IEnumerable<string> LayoutFiles(string root)
    {
        yield return FileName;
        var dir = Path.Combine(root, "UI");
        if (!Directory.Exists(dir)) yield break;
        _ = LayoutPath(root, "check.ui.json");
        foreach (var file in Directory.EnumerateFiles(dir, "*.ui.json").Order(StringComparer.Ordinal))
            yield return Path.GetFileName(file);
    }

    // Compile the authoring documents into one validated runtime snapshot.
    public static UiDocument? LoadProject(string root, string? replacing = null, UiDocument? draft = null)
    {
        var files = LayoutFiles(root).ToList();
        if (replacing != null && !files.Contains(replacing)) files.Add(replacing);
        var parts = new List<UiDocument>();
        long size = 0;
        foreach (var file in files)
        {
            // Do not read deferred files on startup. Saving a draft still checks it against always-on panels.
            if (IsLazy(file))
            {
                if (file == replacing) draft?.Validate();
                continue;
            }
            var doc = file == replacing ? draft : Load(root, file);
            if (doc == null) continue;
            size += System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(doc, Json.UiDocument).Length;
            CheckSize(size);
            parts.Add(doc);
        }
        if (replacing != null && IsLazy(replacing) && draft != null)
            UiLayouts.CheckPermanentIds(parts, draft, replacing);
        if (parts.Count == 0) return null;
        if (parts.Count == 1) { parts[0].Validate(); return parts[0]; }
        var merged = new UiDocument
        {
            Panels = parts.SelectMany(p => p.Panels).ToArray(),
            Templates = parts.SelectMany(p => p.Templates).ToArray(),
            Styles = parts.SelectMany(p => p.Styles).ToArray()
        };
        merged.Validate();
        return merged;
    }
}
