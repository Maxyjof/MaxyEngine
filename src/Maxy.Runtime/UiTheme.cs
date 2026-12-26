namespace Maxy.Runtime;

/// <summary>Named overrides of complete shared styles. Omitted styles fall back to the parent, then the original layout.</summary>
public sealed record UiTheme(string Id, UiStyle[] Styles, string? Parent = null)
{
    /// <summary>Validate the complete theme family, then return a new document ready for Build or Save.</summary>
    public static UiDocument Apply(UiDocument source, string themeId, params UiTheme[] themes)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(themes);
        source.Validate();

        var slots = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < source.Styles.Length; i++) slots.Add(source.Styles[i].Id, i);
        var byId = new Dictionary<string, UiTheme>(StringComparer.Ordinal);
        foreach (var theme in themes)
        {
            if (theme == null || string.IsNullOrWhiteSpace(theme.Id) || theme.Id.Length > 128 ||
                theme.Id.Trim() != theme.Id || theme.Id.Any(char.IsControl))
                throw new InvalidDataException("主题名称应为 1–128 个字符，不能包含控制字符或首尾空白。");
            if (!byId.TryAdd(theme.Id, theme))
                throw new InvalidDataException($"主题「{theme.Id}」重复。");
            if (theme.Styles == null)
                throw new InvalidDataException($"主题「{theme.Id}」缺少样式列表。");
            // Keep color, range and duplicate checks identical to document loading.
            new UiDocument { Styles = theme.Styles }.Validate();
            foreach (var style in theme.Styles)
            {
                if (!slots.TryGetValue(style.Id, out int slot) || source.Styles[slot].Kind != style.Kind)
                    throw new InvalidDataException($"主题「{theme.Id}」的样式「{style.Id}」不存在或控件类型不匹配。");
            }
        }

        UiTheme Lookup(string name) => name != null && byId.TryGetValue(name, out var theme)
            ? theme : throw new InvalidDataException($"找不到主题「{name}」。");

        // Each chain has at most one parent. Iteration avoids recursion on user-authored chains.
        var complete = new HashSet<string>(StringComparer.Ordinal);
        var path = new HashSet<string>(StringComparer.Ordinal);
        foreach (var start in themes)
        {
            path.Clear();
            for (UiTheme? node = start; node != null && !complete.Contains(node.Id);
                 node = node.Parent == null ? null : Lookup(node.Parent))
            {
                if (!path.Add(node.Id))
                    throw new InvalidDataException($"主题「{node.Id}」存在循环继承。");
            }
            complete.UnionWith(path);
        }

        var chain = new Stack<UiTheme>();
        for (UiTheme? node = Lookup(themeId); node != null; node = node.Parent == null ? null : Lookup(node.Parent))
            chain.Push(node);
        var result = source.Styles.ToArray();
        foreach (var theme in chain)
            foreach (var style in theme.Styles)
                result[slots[style.Id]] = style;
        return source with { Styles = result };
    }
}
