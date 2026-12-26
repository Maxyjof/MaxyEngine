using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Maxy.Runtime;

namespace Maxy.Studio;

sealed partial class Studio
{
    // An edit produces one immutable scene snapshot, including multi-object changes.
    void EditSelection(Func<Node, Node> change)
    {
        if (view.Selection.Count == 0) return;
        var items = view.Scene.Items.ToArray();
        foreach (var i in view.Selection) items[i] = change(items[i]);
        Edit(view.Scene with { Items = items });
    }

    void SetEnabled(string name, bool enabled) => EditSelection(n =>
    {
        if (!n.Components.ContainsKey(name) || enabled == !n.DisabledComponents.Contains(name)) return n;
        var disabled = new HashSet<string>(n.DisabledComponents);
        if (enabled) disabled.Remove(name); else disabled.Add(name);
        return n with { DisabledComponents = disabled };
    });

    void InspectSelection(StackPanel body)
    {
        var scene = view.Scene;
        var generation = inspectionGeneration;
        var nodes = view.Selection.Select(i => scene.Items[i]).ToArray();
        body.Children.Add(Label($"已选择 {nodes.Length} 个对象", White, 13, true));
        body.Children.Add(Label("— 表示值不同。编辑后同时应用到全部对象。", Gray, 11));
        body.Children.Add(Box(Label("局部变换", White, 12, true), "424242", 5));
        var selected = view.Selection.ToArray();
        bool Current() => generation == inspectionGeneration && ReferenceEquals(scene, view.Scene) && view.Selection.SetEquals(selected);
        void Sync() => scene = view.Scene;
        TransformFields(body.Children, selected, Current, Sync);
        var common = nodes.Select(n => project.Module.Fields(scene, n)).ToArray();
        foreach (var field in common[0].Where(f => common.All(fields => fields.Contains(f))))
        {
            var label = Label(field.Label, Gray, 12);
            var input = SelectionNumber(selected, Current, Sync, field.Read, field.Write, label, field.Label,
                min: field.Min, max: field.Max);
            input.Tag = field.Key;
            ModuleRow(body.Children, field, label, input);
        }
        if (nodes.All(n => n.Network != null))
        {
            body.Children.Add(Box(Label(NetworkTitle, White, 12, true), "424242", 5));
            NetworkInspector(body.Children, selected, Current, Sync);
        }
        var catalog = Playback.Catalog(project.Module);
        foreach (var key in nodes[0].Components.Keys.Where(k => nodes.All(n => n.Components.ContainsKey(k))))
        {
            var states = nodes.Select(n => !n.DisabledComponents.Contains(key)).Distinct().ToArray();
            var toggle = new CheckBox { Content = Playback.Title(project.Module, key), IsChecked = states.Length == 1 ? states[0] : null };
            toggle.Click += (_, _) => { if (Current()) SetEnabled(key, toggle.IsChecked == true); };
            Help(toggle, Playback.Title(project.Module, key), Playback.Tooltip(project.Module, key) + " 同时启用或禁用所选对象的此组件。");
            body.Children.Add(toggle);
            if (!catalog.TryGetValue(key, out var fields)) continue;
            foreach (var (property, initial) in fields)
            {
                var caption = Label(Playback.Title(project.Module, key, property), Gray, 12);
                caption.TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis;
                var input = SelectionNumber(selected, Current, Sync, n => n.Components[key].GetValueOrDefault(property, initial), (n, value) =>
                {
                    var copy = new Dictionary<string, float>(n.Components[key]) { [property] = value };
                    return n with { Components = new(n.Components) { [key] = copy } };
                }, caption, property);
                input.Tag = key + "." + property;
                ScriptRow(body.Children, key, property, caption, input, initial);
            }
            TypedInspectorFields(body.Children, key, selected, Current, Sync);
        }
    }

    async Task VerifyInspector(Action<string> screenshot)
    {
        if (view.Selected != -1) throw new InvalidOperationException("Unexpected startup selection");
        if (saved.Items.Length == 0) return;
        // Route edit events through the actual inspector controls, including
        // changes in consecutive fields, to catch stale snapshot replacement.
        void Blur(TextBox field, string text)
        {
            field.Text = text;
            field.RaiseEvent(new FocusChangedEventArgs(InputElement.LostFocusEvent));
        }
        Select([0], false);
        var inputs = inspector.GetVisualDescendants().OfType<TextBox>().ToArray();
        var name = inputs.First(input => input.PlaceholderText == "对象名称");
        var x = inputs.First(input => input.PlaceholderText == "—");
        var original = saved.Items[0];
        name.Text = "取消修改";
        name.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
        if (name.Text != original.Name || view.Scene != saved) throw new Exception("Inspector cancel failed");
        var testName = original.Name == "名称测试" ? "名称测试 2" : "名称测试";
        var testX = original.X == 2.375f ? 3.125f : 2.375f;
        var testValue = FormattableString.Invariant($"{testX}");
        Blur(name, testName);
        Blur(x, testValue);
        if (view.Scene.Items[0].Name != testName || view.Scene.Items[0].X != testX)
            throw new Exception("Consecutive inspector commits failed");
        var previousStatus = status.Text;
        Blur(x, "NaN");
        if (x.Text != testValue || view.Scene.Items[0].X != testX) throw new Exception("Inspector invalid edit accepted");
        status.Text = previousStatus;
        Restore(undo, redo); Restore(undo, redo);
        if (view.Scene != saved) throw new Exception("Inspector undo failed");
        bool HasController(Node n) => project.Module.Fields(saved, n).Any(f => f.Key is not ("Metallic" or "Roughness"));
        int target = Array.FindIndex(saved.Items, HasController);
        if (target >= 0)
        {
            Select([target], false); await Task.Delay(130); screenshot("controller");
        }
        int sample = Array.FindIndex(saved.Items, n => n.Kind == "Sphere" &&
            project.Module.Fields(saved, n).Any(f => f.Key == "Metallic"));
        if (sample >= 0)
        {
            Select([sample], false);
            await Task.Delay(130);
            screenshot("material");
            TextBox Field(string key) => inspector.GetVisualDescendants().OfType<TextBox>().Single(t => Equals(t.Tag, key));
            var material = saved.Items[sample].Parameters;
            float metal = material.GetValueOrDefault("Metallic") == 0 ? 1 : 0;
            float rough = material.GetValueOrDefault("Roughness", .7f) == .75f ? .25f : .75f;
            Blur(Field("Metallic"), metal == 0 ? "0" : "1");
            Blur(Field("Roughness"), rough == .75f ? "3/4" : "1/4");
            var changed = view.Scene.Items[sample].Parameters;
            if (changed["Metallic"] != metal || changed["Roughness"] != rough)
                throw new Exception("Material edits failed");
            await Task.Delay(130);
            screenshot("material-edited");
            Restore(undo, redo); Restore(undo, redo);
            if (view.Scene != saved) throw new Exception("Material undo failed");
        }
        int plain = Array.FindIndex(saved.Items, n => !HasController(n) && project.Module.Prefabs.First(p => p.Kind == n.Kind).Scriptable);
        if (plain >= 0)
        {
            Select([plain], false); await Task.Delay(130); screenshot("object");
            var entry = Playback.Catalog(project.Module).FirstOrDefault(pair => !saved.Items[plain].Components.ContainsKey(pair.Key));
            if (entry.Key != null)
            {
                EditSelection(n => n with { Components = new(n.Components) { [entry.Key] = new(entry.Value) } });
                SetEnabled(entry.Key, false);
                if (!view.Scene.Items[plain].DisabledComponents.Contains(entry.Key)) throw new Exception("Disable failed");
                Restore(undo, redo);
                if (view.Selected != plain || view.Scene.Items[plain].DisabledComponents.Count != 0) throw new Exception("Undo failed");
                await Task.Delay(130); screenshot("behaviour");
                Restore(undo, redo);
            }
        }
        if (saved.Items.Length >= 2)
        {
            Select([0, 1], false);
            Blur(inspector.GetVisualDescendants().OfType<TextBox>().First(), testValue);
            if (view.Scene.Items.Take(2).Any(n => n.X != testX)) throw new Exception("Multi-edit failed");
            Restore(undo, redo);
            if (!view.Selection.SetEquals([0, 1]) || view.Scene != saved) throw new Exception("Selection undo failed");
            Restore(redo, undo); Restore(undo, redo);
            await Task.Delay(130); screenshot("multi");
        }
        await VerifyNumberDrag(screenshot);
        Select([], false);
    }
}
