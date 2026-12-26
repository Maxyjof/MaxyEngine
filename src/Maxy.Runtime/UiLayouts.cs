using UI = Maxy.Runtime.GameUI;

namespace Maxy.Runtime;

/// <summary>Game-thread, per-session layouts. Names refer to UI/{name}.lazy.ui.json.</summary>
public sealed class UiLayouts
{
    sealed class Events : IUiController
    {
        internal IUiController? Receiver;
        public void OnUiEvent(string id, UI.Element element) => Receiver?.OnUiEvent(id, element);
    }

    sealed record Entry(string Name, UI.Root View, Events Events, string[] Ids);
    readonly string root;
    readonly IUiController controller;
    readonly IGameUI? source;
    readonly UiInstances? instances;
    readonly UI.Root? permanent;
    readonly Dictionary<string, string> files = new(StringComparer.OrdinalIgnoreCase);
    readonly List<Entry> loaded = [];
    readonly HashSet<string> ids = new(StringComparer.Ordinal);
    UI.Root? cached;

    internal UiLayouts(string root, IUiController controller, UI.Root? permanent, IGameUI? source, UiInstances? instances)
    {
        this.root = root;
        this.controller = controller;
        this.source = source;
        this.instances = instances;
        this.permanent = permanent;
        foreach (var file in UiDocument.LayoutFiles(root).Where(UiDocument.IsLazy))
        {
            _ = UiDocument.LayoutPath(root, file);
            if (!files.TryAdd(file[..^UiDocument.LazySuffix.Length], file))
                throw new InvalidDataException($"按需布局文件名冲突「{file}」。");
        }
    }

    public IReadOnlyCollection<string> Available => files.Keys;
    public bool IsLoaded(string name) => Find(name) != null;
    Entry? Find(string name) => loaded.Find(e => StringComparer.OrdinalIgnoreCase.Equals(e.Name, name));

    /// <summary>Returns the existing view or activates a fresh layout above earlier ones.</summary>
    public UI.Root Load(string name) => Open(name, null, []);

    /// <summary>Apply a theme on first load. Unload before changing an active layout's theme.</summary>
    public UI.Root LoadThemed(string name, string themeId, params UiTheme[] themes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(themeId);
        return Open(name, themeId, themes);
    }

    UI.Root Open(string name, string? themeId, UiTheme[] themes)
    {
        if (Find(name) is { } existing) return existing.View;
        if (!files.TryGetValue(name, out var file)) throw new KeyNotFoundException($"没有按需布局「{name}」。");
        var document = UiDocument.Load(root, file) ?? throw new FileNotFoundException($"找不到布局「{file}」。");
        if (themeId != null) document = UiTheme.Apply(document, themeId, themes);
        UiImages.ValidateAssets(root, document);
        var events = new Events();
        var view = document.Build(events);
        var added = view.Panels.SelectMany(UiInstances.Elements).Select(e => e.Id).ToArray();
        var overlay = source?.Interface;
        var reserved = new HashSet<string>(ids, StringComparer.Ordinal);
        foreach (var other in new[] { permanent, instances?.Current, overlay })
            if (other != null) foreach (var element in other.Panels.SelectMany(UiInstances.Elements)) reserved.Add(element.Id);
        foreach (var id in added)
            if (!reserved.Add(id)) throw new InvalidOperationException($"布局「{file}」中的绑定 ID「{id}」已被占用。");

        loaded.Add(new(name, view, events, added));
        ids.UnionWith(added);
        cached = null;
        events.Receiver = controller;
        return view;
    }

    public bool Unload(string name)
    {
        if (Find(name) is not { } entry) return false;
        entry.Events.Receiver = null;
        ids.ExceptWith(entry.Ids);
        loaded.Remove(entry);
        cached = null;
        return true;
    }

    internal UI.Root? Current => loaded.Count == 0 ? null : cached ??= new UI.Root([.. loaded.SelectMany(e => e.View.Panels)]);
    internal bool ContainsId(string id) => ids.Contains(id);
    internal void CheckOverlay(UI.Root? overlay)
    {
        if (overlay == null || ids.Count == 0) return;
        foreach (var element in overlay.Panels.SelectMany(UiInstances.Elements))
            if (ids.Contains(element.Id)) throw new InvalidOperationException($"按需布局与代码控件 ID「{element.Id}」冲突。");
    }

    internal static void CheckPermanentIds(IEnumerable<UiDocument> permanent, UiDocument lazy, string file)
    {
        static IEnumerable<string> Ids(UiNode node)
        {
            yield return node.Id;
            foreach (var child in node.Children.SelectMany(Ids)) yield return child;
        }
        // Template children are prefixed with a unique panel ID. Their unprefixed names are local.
        var occupied = permanent.SelectMany(d => d.Panels).SelectMany(Ids).ToHashSet(StringComparer.Ordinal);
        foreach (var id in lazy.Panels.SelectMany(Ids))
            if (occupied.Contains(id)) throw new InvalidDataException($"按需布局「{file}」的 ID「{id}」与常驻布局冲突。");
    }
}
