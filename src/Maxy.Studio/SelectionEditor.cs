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
        bool grounded = nodes.Any(n => project.Module.Prefabs.First(p => p.Kind == n.Kind).Grounded);
        bool fixedSize = nodes.Any(n => project.Module.Prefabs.First(p => p.Kind == n.Kind).FixedSize);
        body.Children.Add(Label($"已选择 {nodes.Length} 个对象", White, 13, true));
        body.Children.Add(Label("— 表示值不同。编辑后同时应用到全部对象。", Gray, 11));
        body.Children.Add(Box(Label("局部变换", White, 12, true), "424242", 5));
        var selected = view.Selection.ToArray();
        bool Current() => generation == inspectionGeneration && ReferenceEquals(scene, view.Scene) && view.Selection.SetEquals(selected);
        TextBox MultiNumber(Func<Node, float> get, Func<Node, float, Node> set)
        {
            float? Read()
            {
                float value = get(scene.Items[selected[0]]);
                return selected.All(i => get(scene.Items[i]) == value) ? value : null;
            }
            return InspectorNumber(Read, value =>
            {
                try { EditSelection(n => set(n, value)); }
                catch (InvalidDataException ex) { Log(ex.Message); }
                scene = view.Scene;
            }, Current);
        }
        void RowField(string title, Func<Node, int, float> get, Func<Node, int, float, Node> set, int mask = 7)
        {
            Control Axis(int axis)
            {
                var field = MultiNumber(n => get(n, axis), (n, v) => set(n, axis, v));
                field.IsEnabled = (mask & (1 << axis)) != 0;
                return InspectorAxis(axis, field);
            }
            body.Children.Add(Columns("46,*,*,*", Label(title, Gray, 12), Axis(0), Axis(1), Axis(2)));
        }
        RowField("位置", (n, i) => n.Translation[i], (n, i, v) => i switch { 0 => n with { X = v }, 1 => n with { Y = v }, _ => n with { Z = v } }, grounded ? 5 : 7);
        RowField("旋转", (n, i) => i == 0 ? n.Pitch : i == 1 ? n.Yaw : n.Roll, (n, i, v) => i switch { 0 => n with { Pitch = v % 360 }, 1 => n with { Yaw = v % 360 }, _ => n with { Roll = v % 360 } }, grounded ? 2 : 7);
        if (!fixedSize && !grounded) RowField("缩放", (n, i) => n.Scaling[i], (n, i, v) =>
        {
            var scale = n.Scaling; scale[i] = Math.Clamp(v, .05f, 10);
            return n with { Scale = scale.X, ScaleY = scale.Y / scale.X, ScaleZ = scale.Z / scale.X };
        });
        if (grounded || fixedSize) body.Children.Add(Label("仅显示所有对象都可编辑的轴。", Gray, 11));
        var catalog = Playback.Catalog(project.Module);
        foreach (var key in nodes[0].Components.Keys.Where(k => nodes.All(n => n.Components.ContainsKey(k))))
        {
            var states = nodes.Select(n => !n.DisabledComponents.Contains(key)).Distinct().ToArray();
            var toggle = new CheckBox { Content = Playback.Title(project.Module, key), IsChecked = states.Length == 1 ? states[0] : null };
            toggle.Click += (_, _) => { if (Current()) SetEnabled(key, toggle.IsChecked == true); };
            body.Children.Add(toggle);
            if (!catalog.TryGetValue(key, out var fields)) continue;
            foreach (var (property, initial) in fields)
            {
                var input = MultiNumber(n => n.Components[key].GetValueOrDefault(property, initial), (n, value) =>
                {
                    var copy = new Dictionary<string, float>(n.Components[key]) { [property] = value };
                    return n with { Components = new(n.Components) { [key] = copy } };
                });
                var caption = Label(Playback.Title(project.Module, key, property), Gray, 12);
                ToolTip.SetTip(caption, property);
                body.Children.Add(Columns("84,*", caption, input));
            }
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
        Blur(x, "NaN");
        if (x.Text != testValue || view.Scene.Items[0].X != testX) throw new Exception("Inspector invalid edit accepted");
        Restore(undo, redo); Restore(undo, redo);
        if (view.Scene != saved) throw new Exception("Inspector undo failed");
        int target = Array.FindIndex(saved.Items, n => project.Module.Fields(saved, n).Length > 0);
        if (target >= 0)
        {
            Select([target], false); await Task.Delay(130); screenshot("controller");
        }
        int plain = Array.FindIndex(saved.Items, n => project.Module.Fields(saved, n).Length == 0 && project.Module.Prefabs.First(p => p.Kind == n.Kind).Scriptable);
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
        Select([], false);
    }
}
