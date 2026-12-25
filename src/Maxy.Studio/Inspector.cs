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
    readonly HashSet<string> foldedSections = [];
    int inspectionGeneration;

    void Inspect()
    {
        var generation = ++inspectionGeneration;
        var scene = view.Scene;
        int selected = view.Selected;
        bool Current() => generation == inspectionGeneration && view.Game == null && view.Selected == selected && ReferenceEquals(scene, view.Scene);
        inspector.Children.Clear();
        var summary = new StackPanel { Margin = new Thickness(9, 8), Spacing = 4 };
        inspector.Children.Add(summary);
        var body = summary.Children;

        TextBox Input(string original, Action<string> apply)
        {
            var field = new TextBox
            {
                Text = original,
                MinWidth = 0,
                MinHeight = 0,
                Height = 20,
                FontSize = 12,
                Padding = new Thickness(4, 0),
                Foreground = Ink(White),
                VerticalContentAlignment = VerticalAlignment.Center,
                Background = Ink(Inset),
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(1)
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
        TextBox Number(float value, Action<float> apply) => Input(value.ToString("0.###", CultureInfo.InvariantCulture), s =>
        {
            if (float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) && float.IsFinite(f)) apply(f);
            else Log("请输入有效数字");
        });
        const string axes = "M8 16 V1 M5 4 L8 1 11 4 M8 10 L16 14 M12 15 L16 14 15 10 M8 10 L1 14 M5 15 L1 14 2 10";
        const string code = "M5 3 L0 8 5 13 M11 3 L16 8 11 13 M10 0 L6 16";
        const string sliders = "M0 4 H4 M8 4 H16 M4 2 H8 V6 H4 Z M0 12 H9 M13 12 H16 M9 10 H13 V14 H9 Z";
        void Section(string name, string icon, string? command = null, Action? execute = null, string? behaviour = null)
        {
            var key = icon + name;
            var fields = new StackPanel
            {
                Margin = new Thickness(17, 5, 9, 7),
                Spacing = 2,
                IsVisible = !foldedSections.Contains(key)
            };
            var title = Label(name, White, 12, true);
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            ToolTip.SetTip(title, name);
            var arrow = new Avalonia.Controls.Shapes.Path
            {
                Fill = Ink(Gray),
                Width = 9,
                Height = 9,
                VerticalAlignment = VerticalAlignment.Center
            };
            void DrawArrow() => arrow.Data = Geometry.Parse(fields.IsVisible ? "M0 2 L9 2 4.5 8 Z" : "M2 0 L8 4.5 2 9 Z");
            DrawArrow();
            void ToggleFold()
            {
                fields.IsVisible = !fields.IsVisible;
                if (fields.IsVisible) foldedSections.Remove(key);
                else foldedSections.Add(key);
                DrawArrow();
            }

            var heading = Columns("13,18,*", arrow, VectorIcon(icon, icon == code ? "A6D598" : Gray, 13), title);
            Control header = heading;
            if (behaviour != null)
            {
                var enabled = new CheckBox { IsChecked = !scene.Items[selected].DisabledComponents.Contains(behaviour), MinHeight = 0, MinWidth = 0, Padding = new Thickness(0) };
                enabled.Click += (_, _) => { if (Current()) SetEnabled(behaviour, enabled.IsChecked == true); };
                ToolTip.SetTip(enabled, "启用脚本");
                var scaled = new Viewbox { Height = 16, Width = 16, Child = enabled };
                header = Columns("20,*", scaled, heading);
            }
            heading.Background = Brushes.Transparent;
            heading.PointerPressed += (_, e) =>
            {
                if (e.GetCurrentPoint(heading).Properties.IsLeftButtonPressed) ToggleFold();
            };
            var dots = new StackPanel { Spacing = 2 };
            for (int i = 0; i < 3; i++)
                dots.Children.Add(new Avalonia.Controls.Shapes.Ellipse { Width = 2, Height = 2, Fill = Ink(White) });
            var more = new Button
            {
                Content = dots,
                Background = Brushes.Transparent,
                Padding = new Thickness(0),
                BorderThickness = new Thickness(0),
                Width = 22,
                Height = 21,
                MinHeight = 0,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Focusable = false
            };
            ToolTip.SetTip(more, "组件菜单");
            more.Click += (_, _) =>
            {
                var menu = new ContextMenu();
                if (behaviour != null)
                {
                    var path = Path.Combine(project.Root, "Code", behaviour + ".cs");
                    if (HasCodeProject && File.Exists(path))
                    {
                        var edit = new MenuItem { Header = "在 Rider 中编辑脚本" };
                        edit.Click += (_, _) => OpenSource(path);
                        menu.Items.Add(edit);
                    }
                    var reset = new MenuItem { Header = "恢复脚本默认值" };
                    reset.Click += (_, _) => { if (Current()) Component(behaviour, new()); };
                    menu.Items.Add(reset);
                }
                if (execute != null)
                {
                    var item = new MenuItem { Header = command };
                    item.Click += (_, _) => { if (Current()) execute(); };
                    menu.Items.Add(item);
                }
                var fold = new MenuItem { Header = fields.IsVisible ? "折叠" : "展开" };
                fold.Click += (_, _) => ToggleFold();
                menu.Items.Add(fold);
                menu.Open(more);
            };
            inspector.Children.Add(new Border
            {
                Background = Ink("414141"),
                BorderBrush = Ink("242424"),
                BorderThickness = new Thickness(0, 1, 0, 1),
                Padding = new Thickness(5, 0, 1, 0),
                Height = 24,
                Child = Columns("*,22", header, more)
            });
            inspector.Children.Add(fields);
            body = fields.Children;
        }
        if ((uint)selected >= (uint)scene.Items.Length)
        {
            body.Add(Label("未选择对象", Gray));
            body.Add(Label("在视口拖框或按 Ctrl 多选", Gray, 12));
            return;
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
            var disabled = new HashSet<string>(node.DisabledComponents);
            if (properties == null) disabled.Remove(type);
            Change(node with { Components = entries, DisabledComponents = disabled });
        }
        ComboBox Choices(string[] labels, int index, Action<int> apply)
        {
            var combo = new ComboBox
            {
                ItemsSource = labels,
                SelectedIndex = index,
                FontSize = 12,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(5, 0),
                MinHeight = 0,
                Height = 21,
                CornerRadius = new CornerRadius(1),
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

        if (view.Selection.Count > 1) { InspectSelection(summary); return; }
        var preview = Box(new Image { Source = AssetPreview(def.Kind), Width = 38, Height = 38 }, PanelColor, 0);
        preview.ClipToBounds = true;
        var nameField = Input(node.Name, s =>
        {
            if (s.Length is 0 or > 72) { Log("对象名称长度应为 1 至 72 个字符"); return; }
            Change(node with { Name = s });
        });
        nameField.FontWeight = FontWeight.SemiBold;
        nameField.FontSize = 12;
        nameField.PlaceholderText = "对象名称";
        var kind = Label(def.Title == node.Kind ? def.Title : $"{def.Title}   ·   {node.Kind}", Gray, 11);
        kind.TextTrimming = TextTrimming.CharacterEllipsis;
        kind.Margin = new Thickness(5, 0, 0, 0);
        var identity = new StackPanel { Spacing = 3, Children = { nameField, kind } };
        body.Add(Columns("38,7,*", preview, new Border(), identity));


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
            body.Add(Columns("45,*", Label("父级", Gray, 12), Choices(labels, Array.FindIndex(parents, a => a.Id == node.Parent) + 1,
                i => Change(node with { Parent = i == 0 ? null : parents[i - 1].Id }))));
        }

        Section("变换", axes, "重置变换", () => Change(node with { X = 0, Y = 0, Z = 0, Yaw = 0, Pitch = 0, Roll = 0, Scale = 1, ScaleY = 1, ScaleZ = 1 }));
        void VectorField(string title, Vector3 value, Action<int, float> apply, int disabled = -1)
        {
            Control Axis(int i)
            {
                var axis = Label("XYZ"[i].ToString(), Gray, 11);
                axis.HorizontalAlignment = HorizontalAlignment.Center;
                var entry = Number(value[i], v => apply(i, v));
                entry.Padding = new Thickness(3, 0);
                entry.IsEnabled = disabled < 0 || (disabled & (1 << i)) == 0;
                return Columns("15,*", axis, entry);
            }
            body.Add(Columns("56,*,*,*", Label(title, Gray, 12), Axis(0), Axis(1), Axis(2)));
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
                body.Add(Columns("84,*", Label("等比缩放", Gray, 12), Number(node.Scale, v => Change(node with { Scale = Math.Clamp(v, .5f, 2f) }))));
            else
                VectorField("缩放", node.Scaling, (i, v) =>
                {
                    var scale = node.Scaling;
                    scale[i] = Math.Clamp(v, .05f, 10);
                    Change(node with { Scale = scale.X, ScaleY = scale.Y / scale.X, ScaleZ = scale.Z / scale.X });
                });
        }
        if (def.Grounded) body.Add(Label("地面约束  ·  仅沿 XZ 平面移动", Gray, 11));
        foreach (var group in project.Module.Fields(scene, node).GroupBy(field => field.Group))
        {
            Section(group.Key, sliders, "恢复默认值", () =>
            {
                var updated = node;
                foreach (var field in group) updated = field.Write(updated, field.Default);
                Change(updated);
            });
            foreach (var field in group)
            {
                var input = Number(field.Read(node), value =>
                {
                    try { Change(field.Write(node, value)); }
                    catch (InvalidDataException ex) { Log(ex.Message); }
                });
                ToolTip.SetTip(input, $"{field.Min} – {field.Max} {field.Unit}，Enter 确认");
                body.Add(Columns("84,*,40", Label(field.Label, Gray, 12), input, Label("  " + field.Unit, Gray, 11)));
            }
        }
        if (def.Scriptable && node.Script.Length > 0)
        {
            Section("C# 脚本", code, "清除脚本", () => Change(node with { Script = "" }));
            var scripts = project.Module.Scripts;
            body.Add(Columns("84,*", Label("脚本", Gray, 12), Choices(scripts.Select(s => s + ".cs").Prepend("无脚本").ToArray(),
                Array.IndexOf(scripts, node.Script) + 1,
                i => Change(node with { Script = i == 0 ? "" : scripts[i - 1] }))));
        }
        Button? add = null;
        if (def.Scriptable || node.Components.Count > 0)
        {
            var catalog = Playback.Catalog(project.Module);
            foreach (var (type, properties) in node.Components)
            {
                var caption = Playback.Title(project.Module, type);
                Section(caption == type ? type : caption + "  (" + type + ")", code, "移除组件", () => Component(type, null), type);
                if (!catalog.TryGetValue(type, out var defaults))
                {
                    body.Add(Label("未找到组件类型", Gray, 12)); continue;
                }
                foreach (var (key, initial) in defaults)
                {
                    var unit = Playback.Unit(project.Module, type, key);
                    var name = Label(Playback.Title(project.Module, type, key) + (unit.Length == 0 ? "" : " (" + unit + ")"), Gray, 12); name.TextTrimming = TextTrimming.CharacterEllipsis;
                    ToolTip.SetTip(name, key);
                    body.Add(Columns("84,*", name, Number(properties.GetValueOrDefault(key, initial), v =>
                    {
                        var copy = new Dictionary<string, float>(properties) { [key] = v };
                        Component(type, copy);
                    })));
                }
            }
            var available = catalog.Keys.Except(node.Components.Keys).Order(StringComparer.Ordinal).ToArray();
            if (def.Scriptable)
            {
                add = Btn("添加组件", () =>
                {
                    var menu = new ContextMenu();
                    if (node.Script.Length == 0) foreach (var script in project.Module.Scripts)
                    {
                        var scriptItem = new MenuItem { Header = script + "  (C#)" };
                        scriptItem.Click += (_, _) => Change(node with { Script = script }); menu.Items.Add(scriptItem);
                    }
                    foreach (var type in available)
                    {
                        var item = new MenuItem { Header = Playback.Title(project.Module, type) + "  (" + type + ")" };
                        item.Click += (_, _) => { if (Current()) Component(type, new Dictionary<string, float>(catalog[type])); };
                        menu.Items.Add(item);
                    }
                    menu.Open(add!);
                });
                add.IsEnabled = available.Length > 0 || (node.Script.Length == 0 && project.Module.Scripts.Length > 0);
                add.HorizontalAlignment = HorizontalAlignment.Center;
                add.Width = 185;
                add.Height = 24;
                add.MinHeight = 0;
                add.Padding = new Thickness(0);
                add.Background = Ink("585858");
                add.BorderBrush = Ink("252525");
                add.BorderThickness = new Thickness(1);
                add.CornerRadius = new CornerRadius(2);
                add.Margin = new Thickness(0, 12);
            }
        }

        inspector.Children.Add(new Border { Background = Ink("252525"), Height = 1 });
        if (add != null) inspector.Children.Add(add);
    }
}
