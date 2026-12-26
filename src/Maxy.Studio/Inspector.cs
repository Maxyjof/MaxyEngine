using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Avalonia.Media;
using Maxy.Runtime;

namespace Maxy.Studio;

sealed partial class Studio
{
    readonly HashSet<string> foldedSections = [];
    int inspectionGeneration;

    TextBox? activeInspectorField;
    Action? commitInspectorField;
    bool applyingInspectorField;

    // Unfocusable toolbar buttons and scene picks can invalidate the selection
    // before TextBox.LostFocus. Commit on the tunnel route while it is still valid.
    void CommitInspectorEdit() => commitInspectorField?.Invoke();

    TextBox InspectorInput(Func<string> read, Action<string> apply, Func<bool> current)
    {
        var field = new TextBox
        {
            Text = read(),
            MinWidth = 0, MinHeight = 0, Height = 22,
            FontSize = 12, Padding = new Thickness(4, 0),
            Foreground = Ink(White), Background = Ink("282828"),
            VerticalContentAlignment = VerticalAlignment.Center,
            BorderBrush = Ink("202020"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(2)
        };
        void Commit()
        {
            if (applyingInspectorField || !current()) return;
            var text = field.Text?.Trim() ?? "";
            if (text == read())
            {
                if (field.Text != text) field.Text = text;
                return;
            }
            // Keep the existing tree of inputs so Tab or a click in a different
            // field doesn't destroy its target during focus transfer.
            applyingInspectorField = true;
            try { apply(text); }
            finally { applyingInspectorField = false; }
            if (current()) field.Text = read();
        }
        field.GotFocus += (_, _) =>
        {
            activeInspectorField = field;
            commitInspectorField = Commit;
            field.BorderBrush = Ink("5E9BDC");
        };
        field.LostFocus += (_, _) =>
        {
            if (activeInspectorField == field)
            {
                activeInspectorField = null;
                commitInspectorField = null;
            }
            field.BorderBrush = Ink("202020");
            Commit();
        };
        field.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter && e.Key != Key.Escape) return;
            e.Handled = true;
            if (e.Key == Key.Enter) Commit();
            else if (current()) field.Text = read();
            view.Focus();
        };
        ToolTip.SetTip(field, "Enter 或离开输入框确认，Esc 取消");
        return field;
    }

    TextBox InspectorNumber(Func<float?> read, Action<float> apply, Func<bool> current)
    {
        var field = InspectorInput(() => FormatNumber(read()), s =>
        {
            if (float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && float.IsFinite(value)) apply(value);
            else Log("请输入有效数字", LogLevel.Warning);
        }, current);
        field.PlaceholderText = "—";
        return field;
    }

    void Inspect()
    {
        if (applyingInspectorField) return;
        if (inspectionGeneration == 0)
        {
            AddHandler(PointerPressedEvent, (_, e) =>
            {
                if (activeInspectorField is { } field && e.Source is Visual source &&
                    source != field && !field.IsVisualAncestorOf(source)) CommitInspectorEdit();
            }, RoutingStrategies.Tunnel, handledEventsToo: true);
        }
        activeInspectorField = null;
        commitInspectorField = null;
        refreshBodyInspector = null;
        view.TrackBody(null);
        var generation = ++inspectionGeneration;
        var scene = view.Scene;
        int selected = view.Selected;
        bool playing = view.Game != null;
        bool Current() => generation == inspectionGeneration && (view.Game != null) == playing &&
            view.Selected == selected && ReferenceEquals(scene, view.Scene);
        inspector.Children.Clear();
        var summary = new StackPanel { Margin = new Thickness(10, 9), Spacing = 6 };
        inspector.Children.Add(summary);
        var body = summary.Children;
        if (playing)
        {
            var playMark = VectorIcon("M3 2L15 9L3 16Z", "AED7FF", 11);
            var reminder = Label("试玩中   ·   停止后还原临时修改", "C4E1FF", 11);
            body.Add(Box(Columns("19,*", playMark, reminder), "344A60", 5, 2));
        }

        const string axes = AxesIcon;
        const string code = CodeIcon;
        const string sliders = "M0 4 H4 M8 4 H16 M4 2 H8 V6 H4 Z M0 12 H9 M13 12 H16 M9 10 H13 V14 H9 Z";
        var sectionFolds = new List<Action<bool>>();
        void Section(string name, string icon, string? command = null, Action? execute = null, string? behaviour = null)
        {
            var key = icon + name;
            var fields = new StackPanel
            {
                Margin = new Thickness(15, 7, 10, 8),
                Spacing = 4,
                IsVisible = !foldedSections.Contains(key)
            };
            var title = Label(name, White, 12, true);
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            ToolTip.SetTip(title, name);
            var arrow = new Avalonia.Controls.Shapes.Path
            {
                Fill = Ink(Gray),
                Width = 10,
                Height = 10,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            void DrawArrow() => arrow.Data = Geometry.Parse(fields.IsVisible ? "M1 3 L9 3 5 7 Z" : "M3 1 L7 5 3 9 Z");
            DrawArrow();
            void ShowFields(bool show)
            {
                fields.IsVisible = show;
                if (fields.IsVisible) foldedSections.Remove(key);
                else foldedSections.Add(key);
                DrawArrow();
            }

            sectionFolds.Add(ShowFields);
            void ToggleFold() => ShowFields(!fields.IsVisible);
            void FoldAll(bool show)
            {
                foreach (var toggle in sectionFolds) toggle(show);
            }
            var tint = icon == code ? "A6D598" : icon == axes ? "A0C7ED" : "C9CDD1";
            var symbol = VectorIcon(behaviour == null ? icon : ComponentPath(behaviour), behaviour == null ? tint : "CDCDCD", 14);
            var header = Columns("14,22,*", arrow, symbol, title);
            header.Tag = "Component.Header";
            title.Margin = new Thickness(3, 0, 0, 0);
            if (behaviour != null)
            {
                var enabled = new CheckBox { IsChecked = !scene.Items[selected].DisabledComponents.Contains(behaviour), MinHeight = 0, MinWidth = 0, Padding = new Thickness(0) };
                enabled.Click += (_, _) => { if (Current()) SetEnabled(behaviour, enabled.IsChecked == true); };
                ToolTip.SetTip(enabled, "启用脚本");
                CompactCheck(enabled, 14);
                header.ColumnDefinitions[2].Width = new GridLength(20);
                header.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
                Grid.SetColumn(title, 3);
                Put(header, enabled, 2);
                if (enabled.IsChecked != true) title.Foreground = Ink("A6ABB0");
            }
            header.Background = Brushes.Transparent;
            ToolTip.SetTip(arrow, "折叠或展开组件   ·   Alt + 单击同时操作全部组件");
            header.PointerPressed += (_, e) =>
            {
                if (e.Handled || !e.GetCurrentPoint(header).Properties.IsLeftButtonPressed) return;
                if (e.Source is CheckBox || e.Source is Visual v && v.GetVisualAncestors().OfType<CheckBox>().Any()) return;
                if (e.KeyModifiers.HasFlag(KeyModifiers.Alt)) FoldAll(!fields.IsVisible);
                else ToggleFold();
                e.Handled = true;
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
            Describe(more, name + " · 组件菜单");
            ContextMenu BuildSectionMenu()
            {
                var menu = new ContextMenu();
                var target = scene.Items[selected];
                if (behaviour != null)
                {
                    var path = Path.Combine(project.Root, "Code", behaviour + ".cs");
                    if (HasCodeProject && File.Exists(path))
                        menu.Items.Add(NodeCommand("在 Rider 中编辑脚本", CodeIcon, () => OpenSource(path)));
                    bool enabled = !target.DisabledComponents.Contains(behaviour);
                    menu.Items.Add(NodeCommand(enabled ? "禁用组件" : "启用组件", CodeIcon,
                        () => { if (Current()) SetEnabled(behaviour, !enabled); }));
                    menu.Items.Add(NodeCommand("恢复脚本默认值", RefreshIcon,
                        () => { if (Current()) Component(behaviour, new()); }));
                    menu.Items.Add(NodeCommand("复制组件值", CopyNodeIcon, () =>
                    {
                        if (Current()) copiedFields = (behaviour, new(target.Components[behaviour]));
                    }));
                    var values = copiedFields;
                    var catalog = Playback.Catalog(project.Module);
                    menu.Items.Add(NodeCommand("粘贴组件值", PasteNodeIcon, () =>
                    {
                        if (Current() && values is { } source) Component(behaviour, new(source.Values));
                    }, values is { } copy && copy.Type == behaviour &&
                       catalog.TryGetValue(behaviour, out var fieldsByName) && copy.Values.Keys.All(fieldsByName.ContainsKey)));
                }
                else if (icon == axes)
                {
                    TransformCommands(menu.Items, [target], Current);
                    menu.Items.Add(new Separator());
                    menu.Items.Add(NodeCommand("重置位置", MovePath, () =>
                    {
                        if (Current()) Change(target with { X = 0, Y = 0, Z = 0 });
                    }));
                    menu.Items.Add(NodeCommand("重置旋转", RotatePath, () =>
                    {
                        if (Current()) Change(target with { Pitch = 0, Yaw = 0, Roll = 0 });
                    }));
                    menu.Items.Add(NodeCommand("重置缩放", ScalePath, () =>
                    {
                        if (Current()) Change(target with { Scale = 1, ScaleY = 1, ScaleZ = 1 });
                    }, project.Module.Prefabs.Any(p => p.Kind == target.Kind && !p.FixedSize)));
                }
                if (execute != null && command != null)
                    menu.Items.Add(NodeCommand(command, icon == code ? DeleteNodeIcon : RefreshIcon,
                        () => { if (Current()) execute(); }, !playing || icon != code));
                if (menu.Items.Count > 0) menu.Items.Add(new Separator());
                bool expanded = fields.IsVisible;
                menu.Items.Add(NodeCommand(expanded ? "折叠" : "展开", expanded ? FoldNodeIcon : UnfoldNodeIcon, ToggleFold));
                if (sectionFolds.Count > 1)
                    menu.Items.Add(NodeCommand(expanded ? "全部折叠" : "全部展开", expanded ? FoldNodeIcon : UnfoldNodeIcon,
                        () => FoldAll(!expanded)));
                return menu;
            }
            more.Tag = "Section." + name;
            more.CommandParameter = (Func<ContextMenu>)BuildSectionMenu;
            more.Click += (_, _) => BuildSectionMenu().Open(more);
            header.ContextRequested += (_, e) =>
            {
                e.Handled = true;
                var menu = BuildSectionMenu();
                menu.Placement = PlacementMode.Pointer;
                menu.Open(header);
            };
            inspector.Children.Add(new Border
            {
                Background = Ink("414141"),
                BorderBrush = Ink("242424"),
                BorderThickness = new Thickness(0, 1, 0, 1),
                Padding = new Thickness(6, 0, 4, 0),
                Height = 28,
                Child = Columns("*,22", header, more)
            });
            inspector.Children.Add(fields);
            body = fields.Children;
        }
        if ((uint)selected >= (uint)scene.Items.Length)
        {
            summary.Margin = new Thickness(14, 20);
            summary.Spacing = 8;
            body.Add(Caption(Cube, "未选择对象", "9299A2", 16));
            var hint = Label("在层级或场景中选择对象，即可编辑属性。按住 Ctrl 可多选。", Gray, 12);
            hint.TextWrapping = TextWrapping.Wrap;
            body.Add(hint);
            return;
        }
        var node = scene.Items[selected];
        var def = project.Module.Prefabs.FirstOrDefault(p => p.Kind == node.Kind) ?? new Prefab(node.Kind, node.Kind, .5f, 2);
        void Change(Node updated)
        {
            if (!Current() || updated == node) return;
            var next = scene.Items.ToArray(); next[selected] = updated;
            Edit(scene with { Items = next });
            if (applyingInspectorField)
            {
                scene = view.Scene;
                node = scene.Items[selected];
            }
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
                IsEnabled = !playing,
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
        bool inactive = scene.InactiveIds().Contains(node.Id);
        var preview = Btn("", () => { });
        preview.Tag = "Object.Icon";
        preview.Width = preview.Height = 36;
        preview.VerticalAlignment = VerticalAlignment.Center;
        preview.Padding = new Thickness(2);
        preview.Content = ObjectGlyph(def, node, inactive, 20);
        preview.IsEnabled = !playing;
        Describe(preview, ObjectStyle(def, node, inactive).Hint + "   ·   单击选择图标");
        preview.Click += (_, _) => { if (Current()) IconMenu(node, Change).Open(preview); };
        var nameField = InspectorInput(() => node.Name, s =>
        {
            if (s.Length is 0 or > 72) { Log("对象名称长度应为 1 至 72 个字符", LogLevel.Warning); return; }
            Change(node with { Name = s });
        }, Current);
        nameField.IsReadOnly = playing;
        nameField.FontWeight = FontWeight.SemiBold;
        nameField.FontSize = 12;
        nameField.PlaceholderText = "对象名称";
        var kind = Label(def.Title == node.Kind ? def.Title : $"{def.Title}   ·   {node.Kind}", Gray, 11);
        kind.TextTrimming = TextTrimming.CharacterEllipsis;
        kind.Margin = new Thickness(project.Module.SupportsActivation ? 27 : 4, 0, 0, 0);
        Control identityRow = nameField;
        if (project.Module.SupportsActivation)
        {
            var active = new CheckBox { IsChecked = !node.Inactive, Tag = "Object.Active",
                MinHeight = 0, MinWidth = 0, Padding = new Thickness(0) };
            CompactCheck(active, 16);
            Describe(active, inactive && !node.Inactive ? "父对象已停用" : "启用对象及其子对象（保留子对象自身开关）");
            active.Click += (_, _) => Change(node with { Inactive = active.IsChecked != true });
            identityRow = Columns("23,*", active, nameField);
        }
        var identity = new StackPanel { Spacing = 3, Children = { identityRow, kind } };
        body.Add(Columns("36,8,*", preview, new Border(), identity));
        if (node.SnapshotSource is { } snapshot)
        {
            bool exists = SourceExists(snapshot);
            var line = Label((exists ? "快照来源   " : "来源缺失   ") + snapshot, exists ? "91C5FF" : "F18A82", 11);
            line.TextTrimming = TextTrimming.CharacterEllipsis;
            Describe(line, snapshot + "   ·   独立快照，不会随源文件自动更新");
            body.Add(line);
        }
        preview.ContextRequested += (_, e) =>
        {
            e.Handled = true;
            if (Current()) ObjectMenu(true).Open(preview);
        };


        if (!def.RootOnly)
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
            body.Add(Columns("50,*", Label("父级", Gray, 12), Choices(labels, Array.FindIndex(parents, a => a.Id == node.Parent) + 1,
                i => Change(node with { Parent = i == 0 ? null : parents[i - 1].Id }))));
        }

        Section("变换", axes, "重置变换", () => Change(node with { X = 0, Y = 0, Z = 0, Yaw = 0, Pitch = 0, Roll = 0, Scale = 1, ScaleY = 1, ScaleZ = 1 }));
        int[] indices = [selected];
        void Sync()
        {
            scene = view.Scene;
            node = scene.Items[selected];
        }
        TransformFields(body, indices, Current, Sync);
        if (playing && Playback.VisualState(scene, view.Game).Game is IPhysicsDebug debug && debug.BodyCount(node.Id) > 0)
        {
            Section("刚体监视   ·   世界空间", Cube);
            BodyInspector(body, debug, node.Id, Current);
        }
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
                var label = Label(field.Label, Gray, 12);
                label.TextTrimming = TextTrimming.CharacterEllipsis;
                var input = SelectionNumber(indices, Current, Sync, field.Read, field.Write, label, field.Label,
                    min: field.Min, max: field.Max);
                input.Tag = field.Key;
                ToolTip.SetTip(input, $"{field.Min} – {field.Max} {field.Unit}，Enter 或失焦确认");
                body.Add(Columns("84,*,40", label, input, Label("  " + field.Unit, Gray, 11)));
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
            foreach (var type in node.Components.Keys)
            {
                var caption = Playback.Title(project.Module, type);
                Section(caption == type ? type : caption + "  (" + type + ")", code, "移除组件", () => Component(type, null), type);
                var source = Path.Combine(project.Root, "Code", type + ".cs");
                if (HasCodeProject && File.Exists(source))
                {
                    var script = Btn("", () => OpenSource(source));
                    script.Content = Caption(code, type + ".cs", "A6D598", 12);
                    script.Background = Ink(Inset);
                    script.HorizontalContentAlignment = HorizontalAlignment.Left;
                    script.HorizontalAlignment = HorizontalAlignment.Stretch;
                    script.Height = 22;
                    script.Padding = new Thickness(6, 0);
                    ToolTip.SetTip(script, "在 Rider 中编辑脚本");
                    body.Add(Columns("84,*", Label("脚本", Gray, 12), script));
                }
                if (!catalog.TryGetValue(type, out var defaults))
                {
                    body.Add(Label("未找到组件类型", Gray, 12)); continue;
                }
                foreach (var (key, initial) in defaults)
                {
                    var unit = Playback.Unit(project.Module, type, key);
                    var name = Label(Playback.Title(project.Module, type, key), Gray, 12);
                    name.TextTrimming = TextTrimming.CharacterEllipsis;
                    var input = SelectionNumber(indices, Current, Sync,
                        n => n.Components[type].GetValueOrDefault(key, initial), (n, v) =>
                        {
                            var copy = new Dictionary<string, float>(n.Components[type]) { [key] = v };
                            return n with { Components = new(n.Components) { [type] = copy } };
                        }, name, key);
                    input.Tag = type + "." + key;
                    if (unit.Length == 0) body.Add(Columns("84,*", name, input));
                    else
                    {
                        var suffix = Label("  " + unit, Gray, 11);
                        suffix.TextTrimming = TextTrimming.CharacterEllipsis;
                        ToolTip.SetTip(suffix, unit);
                        body.Add(Columns("84,*,40", name, input, suffix));
                    }
                }
            }
            var available = catalog.Keys.Except(node.Components.Keys).Order(StringComparer.Ordinal).ToArray();
            if (def.Scriptable && !playing)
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
                        var caption = Playback.Title(project.Module, type);
                        var item = new MenuItem { Icon = VectorIcon(ComponentPath(type)), Header = caption == type ? type : caption + "  (" + type + ")" };
                        item.Click += (_, _) => { if (Current()) Component(type, new Dictionary<string, float>(catalog[type])); };
                        menu.Items.Add(item);
                    }
                    menu.Open(add!);
                });
                add.IsEnabled = available.Length > 0 || (node.Script.Length == 0 && project.Module.Scripts.Length > 0);
                add.Content = Caption("M1 8H15M8 1V15", "添加组件", White, 11);
                add.HorizontalAlignment = HorizontalAlignment.Center;
                add.Width = 185;
                add.Height = 26;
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
