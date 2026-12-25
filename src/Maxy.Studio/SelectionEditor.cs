using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Maxy.Runtime;

namespace Maxy.Studio;

sealed partial class Studio
{
    // An edit produces one immutable scene snapshot, including multi-object changes.
    void EditSelection(Func<Node, Node> change)
    {
        if (Locked() || view.Selection.Count == 0) return;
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
        body.Children.Add(Label("— 表示值不同。Enter 同时修改所选对象。", Gray, 11));
        body.Children.Add(Box(Label("局部变换", White, 12, true), "424242", 5));
        void RowField(string title, Func<Node, int, float> get, Func<Node, int, float, Node> set, int mask = 7)
        {
            Control Axis(int axis)
            {
                var values = nodes.Select(n => get(n, axis)).Distinct().ToArray();
                string initial = values.Length == 1 ? values[0].ToString("0.###", CultureInfo.InvariantCulture) : "";
                var field = new TextBox
                {
                    Text = initial,
                    PlaceholderText = "—",
                    IsEnabled = (mask & (1 << axis)) != 0,
                    Background = Ink(Inset),
                    Foreground = Ink(White),
                    FontSize = 12,
                    Height = 21,
                    MinWidth = 0,
                    MinHeight = 0,
                    BorderThickness = new Thickness(0),
                    Padding = new Thickness(3, 0),
                    VerticalContentAlignment = VerticalAlignment.Center
                };
                field.LostFocus += (_, _) => field.Text = initial;
                field.KeyDown += (_, e) =>
                {
                    if (e.Key != Key.Enter && e.Key != Key.Escape) return;
                    e.Handled = true;
                    string value = field.Text?.Trim() ?? "";
                    if (e.Key == Key.Enter && value != initial && generation == inspectionGeneration && ReferenceEquals(view.Scene, scene))
                    {
                        if (float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float f) && float.IsFinite(f))
                            EditSelection(n => set(n, axis, f));
                        else Log("请输入有效数字");
                    }
                    view.Focus();
                };
                return Columns("15,*", Label(" XYZ"[axis + 1].ToString(), Gray, 11), field);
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
        foreach (var key in nodes[0].Components.Keys.Where(k => nodes.All(n => n.Components.ContainsKey(k))))
        {
            var states = nodes.Select(n => !n.DisabledComponents.Contains(key)).Distinct().ToArray();
            var toggle = new CheckBox { Content = Playback.Title(project.Module, key), IsChecked = states.Length == 1 ? states[0] : null };
            toggle.Click += (_, _) => { if (generation == inspectionGeneration) SetEnabled(key, toggle.IsChecked == true); };
            body.Children.Add(toggle);
        }
    }

    async Task VerifyInspector(Action<string> screenshot)
    {
        if (view.Selected != -1) throw new InvalidOperationException("Unexpected startup selection");
        if (saved.Items.Length == 0) return;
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
            EditSelection(n => n with { X = 2.375f });
            if (view.Scene.Items.Take(2).Any(n => n.X != 2.375f)) throw new Exception("Multi-edit failed");
            Restore(undo, redo);
            if (!view.Selection.SetEquals([0, 1]) || view.Scene != saved) throw new Exception("Selection undo failed");
            Restore(redo, undo); Restore(undo, redo);
            await Task.Delay(130); screenshot("multi");
        }
        Select([], false);
    }
}
