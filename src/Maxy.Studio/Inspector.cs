using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Maxy.Runtime;

namespace Maxy.Studio;

sealed partial class Studio
{
    int inspectionGeneration;

    void Inspect()
    {
        var generation = ++inspectionGeneration;
        var scene = view.Scene;
        int selected = view.Selected;
        bool Current() => generation == inspectionGeneration && view.Game == null && view.Selected == selected && ReferenceEquals(scene, view.Scene);
        var body = inspector.Children;
        body.Clear();

        TextBox Input(string original, Action<string> apply)
        {
            var field = new TextBox
            {
                Text = original,
                MinWidth = 0,
                MinHeight = 27,
                Height = 28,
                FontSize = 12,
                Padding = new Thickness(5, 4),
                VerticalContentAlignment = VerticalAlignment.Center,
                Background = Ink(Inset),
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(4)
            };
            field.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter && e.Key != Key.Escape) return;
                e.Handled = true;
                var value = field.Text?.Trim() ?? "";
                field.Text = original;
                if (e.Key == Key.Enter && Current() && value != original) apply(value);
                view.Focus();
            };
            field.LostFocus += (_, _) => field.Text = original;
            ToolTip.SetTip(field, "Enter 确认，Esc 取消");
            return field;
        }
        TextBox Number(float value, Action<float> apply) => Input(value.ToString("0.00#", CultureInfo.InvariantCulture), s =>
        {
            if (float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) && float.IsFinite(f)) apply(f);
            else Log("请输入有效数字");
        });
        void Section(string name, Control? action = null)
        {
            body.Add(new Border { Background = Ink("363946"), Height = 1, Margin = new Thickness(0, 4, 0, 1) });
            var title = Label(name, White, 13, true);
            body.Add(action == null ? title : Columns("*,Auto", title, action));
        }
        void Speed()
        {
            Section("场景设置");
            body.Add(Columns("*,88", Label("运行速度", Gray, 12), Number(scene.Speed, v => Edit(scene with { Speed = Math.Clamp(v, 1, 12) }))));
        }
        if ((uint)selected >= (uint)scene.Items.Length)
        {
            body.Add(Label("未选择对象", Gray));
            body.Add(Label("在视口拖框或按 Ctrl 多选", Gray, 12));
            Speed(); return;
        }
        var node = scene.Items[selected];
        var def = project.Module.Prefabs.FirstOrDefault(p => p.Kind == node.Kind) ?? new Prefab(node.Kind, node.Kind, .5f, 2);
        void Change(Node updated)
        {
            if (!Current() || updated == node) return;
            var next = scene.Items.ToArray(); next[selected] = updated;
            Edit(scene with { Items = next });
        }
        void Component(string type, Dictionary<string, float>? properties)
        {
            var entries = new Dictionary<string, Dictionary<string, float>>(node.Components);
            if (properties == null) entries.Remove(type);
            else entries[type] = properties;
            Change(node with { Components = entries });
        }
        ComboBox Choices(string[] labels, int index, Action<int> apply)
        {
            var combo = new ComboBox
            {
                ItemsSource = labels,
                SelectedIndex = index,
                FontSize = 12,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(8, 4),
                MinHeight = 29,
                Height = 29,
                VerticalContentAlignment = VerticalAlignment.Center,
                Background = Ink(Inset),
                BorderThickness = new Thickness(0)
            };
            combo.SelectionChanged += (_, _) =>
            {
                int i = combo.SelectedIndex;
                if (i >= 0 && i < labels.Length && i != index && Current()) apply(i);
            };
            return combo;
        }

        var title = Label(def.Title, def.Tint, 14, true);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        var badge = Box(Label(node.Kind, Mint, 11, true), "303A57", 5, 4);
        body.Add(Columns("*,Auto", title, badge));
        if (view.Selection.Count > 1) body.Add(Label($"已选 {view.Selection.Count} 个，编辑当前对象", Mint, 11));
        body.Add(Columns("43,*", Label("名称", Gray, 12), Input(node.Name, s =>
        {
            if (s.Length is 0 or > 72) { Log("对象名称长度应为 1 至 72 个字符"); return; }
            Change(node with { Name = s });
        })));

        if (!def.Grounded)
        {
            // A node cannot become its own ancestor. Scene validation remains authoritative.
            var children = scene.Items.ToLookup(n => n.Parent);
            var blocked = new HashSet<Guid>();
            var queue = new Queue<Guid>(); queue.Enqueue(node.Id);
            while (queue.TryDequeue(out var id))
            {
                if (!blocked.Add(id)) continue;
                foreach (var child in children[id]) queue.Enqueue(child.Id);
            }
            var parents = scene.Items.Where(a => !blocked.Contains(a.Id)).ToArray();
            var labels = parents.Select(n => n.Name).Prepend("无（场景根节点）").ToArray();
            body.Add(Columns("43,*", Label("父级", Gray, 12), Choices(labels, Array.FindIndex(parents, a => a.Id == node.Parent) + 1,
                i => Change(node with { Parent = i == 0 ? null : parents[i - 1].Id }))));
        }

        Section("变换    Transform", Btn("重置", () => Change(node with { X = 0, Y = 0, Z = 0, Yaw = 0, Pitch = 0, Roll = 0, Scale = 1, ScaleY = 1, ScaleZ = 1 })));
        void VectorField(string title, Vector3 value, Action<int, float> apply, int disabled = -1)
        {
            Control Axis(int i)
            {
                if ((disabled & (1 << i)) != 0 && disabled >= 0)
                    return Box(Label("—", Gray, 11), Inset, 5, 3);
                var entry = Number(value[i], v => apply(i, v));
                return Columns("14,*", Label("XYZ"[i].ToString(), i switch { 0 => "FB8589", 1 => "72DF9C", _ => "87B3FF" }, 11, true), entry);
            }
            body.Add(Columns("36,*,5,*,5,*", Label(title, Gray, 12), Axis(0), new Border(), Axis(1), new Border(), Axis(2)));
        }
        VectorField("位置", node.Translation, (i, v) => Change(i switch
        {
            0 => node with { X = v },
            1 => node with { Y = v },
            _ => node with { Z = v }
        }), def.Grounded ? 2 : 0);
        VectorField("旋转", new(node.Pitch, node.Yaw, node.Roll), (i, v) => Change(i switch
        {
            0 => node with { Pitch = v % 360 },
            1 => node with { Yaw = v % 360 },
            _ => node with { Roll = v % 360 }
        }), def.Grounded ? 5 : 0);
        if (!def.FixedSize)
        {
            if (def.Grounded)
                body.Add(Columns("*,88", Label("等比缩放", Gray, 12), Number(node.Scale, v => Change(node with { Scale = Math.Clamp(v, .5f, 2f) }))));
            else
                VectorField("缩放", node.Scaling, (i, v) =>
                {
                    var scale = node.Scaling;
                    scale[i] = Math.Clamp(v, .05f, 10);
                    Change(node with { Scale = scale.X, ScaleY = scale.Y / scale.X, ScaleZ = scale.Z / scale.X });
                });
        }
        if (def.Grounded) body.Add(Label("地面约束  ·  仅沿 XZ 平面移动", Gray, 11));
        if (def.Scriptable && project.Module.Scripts.Length > 0)
        {
            Section("脚本    C#");
            var scripts = project.Module.Scripts;
            body.Add(Choices(scripts.Select(s => s + ".cs").Prepend("无脚本").ToArray(),
                Array.IndexOf(scripts, node.Script) + 1,
                i => Change(node with { Script = i == 0 ? "" : scripts[i - 1] })));
        }
        if (def.Scriptable || node.Components.Count > 0)
        {
            var catalog = Playback.Catalog(project.Module);
            foreach (var (type, properties) in node.Components)
            {
                Section(type, Btn("移除", () => Component(type, null)));
                if (!catalog.TryGetValue(type, out var defaults))
                {
                    body.Add(Label("未找到组件类型", Gray, 12)); continue;
                }
                foreach (var (key, initial) in defaults)
                {
                    var name = Label(key, Gray, 12); name.TextTrimming = TextTrimming.CharacterEllipsis;
                    ToolTip.SetTip(name, key);
                    body.Add(Columns("*,88", name, Number(properties.GetValueOrDefault(key, initial), v =>
                    {
                        var copy = new Dictionary<string, float>(properties) { [key] = v };
                        Component(type, copy);
                    })));
                }
            }
            var available = catalog.Keys.Except(node.Components.Keys).Order(StringComparer.Ordinal).ToArray();
            if (def.Scriptable && available.Length > 0)
            {
                var chooser = Choices(available.Prepend("＋   添加组件").ToArray(), 0, i =>
                {
                    var type = available[i - 1];
                    Component(type, new Dictionary<string, float>(catalog[type]));
                });
                chooser.Background = Ink("303C64"); chooser.Foreground = Ink(White);
                body.Add(chooser);
            }
        }
        Speed();
        body.Add(Label("数值按 Enter 应用  ·  Esc 取消", Gray, 11));
    }
}
