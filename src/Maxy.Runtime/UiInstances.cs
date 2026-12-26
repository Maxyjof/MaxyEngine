using UI = Maxy.Runtime.GameUI;

namespace Maxy.Runtime;

/// <summary>Game-thread UI templates for one play session. Removal detaches callbacks even if the same ID is reused.</summary>
public sealed class UiInstances
{
    sealed class Events : IUiController
    {
        internal IUiController? Receiver;
        public void OnUiEvent(string id, UI.Element element) => Receiver?.OnUiEvent(id, element);
    }

    sealed record Instance(UI.Panel Panel, Events Events);
    readonly UiDocument document;
    readonly IUiController controller;
    readonly IGameUI? source;
    readonly HashSet<string> layoutIds;
    readonly Dictionary<string, Instance> instances = new(StringComparer.Ordinal);
    readonly Dictionary<string, UI.Element> controls = new(StringComparer.Ordinal);
    readonly List<UI.Panel> panels = [];
    UI.Root? cached;

    internal UiInstances(UiDocument document, IUiController controller, UI.Root layout, IGameUI? source)
    {
        this.document = document;
        this.controller = controller;
        this.source = source;
        layoutIds = layout.Panels.SelectMany(Elements).Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
    }

    public int Count => instances.Count;
    internal UiLayouts? Layouts { get; set; }

    internal static void ValidateId(string instanceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(instanceId);
        if (instanceId.Length > 128 || instanceId != instanceId.Trim() || instanceId.Contains('/') || instanceId.Any(char.IsControl))
            throw new ArgumentException("实例 ID 最长 128 个字符，不能包含斜杠、控制字符或首尾空白。", nameof(instanceId));
    }

    public UI.Panel Add(string templateId, string instanceId, Guid? target = null)
    {
        var events = new Events();
        var panel = document.Instantiate(templateId, instanceId, target, events);
        var elements = Elements(panel).ToArray();
        var overlay = source?.Interface;
        foreach (var element in elements)
            if (controls.ContainsKey(element.Id) || layoutIds.Contains(element.Id) || Layouts?.ContainsId(element.Id) == true || overlay?.Find<UI.Element>(element.Id) != null)
                throw new InvalidOperationException($"UI 绑定 ID「{element.Id}」已被占用。");

        instances.Add(instanceId, new(panel, events));
        foreach (var element in elements) controls.Add(element.Id, element);
        panels.Add(panel);
        events.Receiver = controller;
        cached = null;
        return panel;
    }

    public T? Find<T>(string instanceId, string localId) where T : UI.Element =>
        instances.ContainsKey(instanceId) ? controls.GetValueOrDefault($"{instanceId}/{localId}") as T : null;

    public bool Remove(string instanceId)
    {
        if (!instances.Remove(instanceId, out var instance)) return false;
        instance.Events.Receiver = null;
        foreach (var element in Elements(instance.Panel)) controls.Remove(element.Id);
        panels.Remove(instance.Panel);
        cached = null;
        return true;
    }

    public void Clear()
    {
        foreach (var instance in instances.Values) instance.Events.Receiver = null;
        instances.Clear();
        controls.Clear();
        panels.Clear();
        cached = null;
    }

    internal UI.Root? Current => panels.Count == 0 ? null : cached ??= new UI.Root([.. panels]);

    internal void CheckOverlay(UI.Root? overlay)
    {
        if (overlay == null || Count == 0) return;
        foreach (var element in overlay.Panels.SelectMany(Elements))
            if (controls.ContainsKey(element.Id))
                throw new InvalidOperationException($"UI 绑定 ID「{element.Id}」与动态模板实例冲突。");
    }

    internal static IEnumerable<UI.Element> Elements(UI.Element item)
    {
        if (!string.IsNullOrEmpty(item.Id)) yield return item;
        if (item is UI.Panel panel)
            foreach (var child in Elements(panel.Content)) yield return child;
        if (item is UI.Layout layout)
            foreach (var element in layout.Children)
                foreach (var child in Elements(element)) yield return child;
    }
}
