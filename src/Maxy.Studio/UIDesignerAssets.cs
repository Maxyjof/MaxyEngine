using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Maxy.Runtime;

namespace Maxy.Studio;

sealed partial class Studio
{
    sealed partial class LayoutEditor
    {
        void AddAssetTools(StackPanel tools)
        {
            Button documents = null!, styles = null!;
            documents = Tool(StackIcon, "布局 ▾", "切换布局文件。普通布局随项目启动，按需布局由游戏代码加载。", () =>
            {
                if (interactive) { Notify("请先退出交互预览。"); return; }
                try
                {
                    var menu = new ContextMenu();
                    foreach (var name in UiDocument.LayoutFiles(root))
                    {
                        var item = new MenuItem { Header = (activeFile == name ? "✓  " : "    ") + name + (UiDocument.IsLazy(name) ? "    ·    按需" : "") };
                        item.Click += (_, _) => OpenLayout(name);
                        menu.Items.Add(item);
                    }
                    menu.Items.Add(new Separator());
                    var add = new MenuItem { Header = "新建布局…" };
                    add.Click += (_, _) => NewLayout();
                    menu.Items.Add(add);
                    menu.Open(documents);
                }
                catch (Exception ex) { Notify(ex.Message, true); }
            });
            styles = Tool(GearIcon, "样式 ▾", "为当前布局应用主题，或选中文本、面板管理共享样式。", () => StyleMenu(styles));
            tools.Children.Add(documents);
            tools.Children.Add(styles);
        }

        async void NewLayout()
        {
            if (Dirty) { Notify("请先保存布局或重载，再创建文件。", true); return; }
            var dialog = new Window
            {
                Title = "新建 UI 布局", Width = 402, Height = 212, CanResize = false,
                FontFamily = Window.FontFamily, Background = Ink(Body),
                WindowStartupLocation = WindowStartupLocation.CenterOwner
            };
            var box = new TextBox { PlaceholderText = "例如 Inventory" };
            var lazy = new CheckBox { Content = "由代码按需加载", IsChecked = false };
            var hint = Label("保存在 UI 目录，自动添加 .ui.json 后缀。", Gray, 12);
            Describe(lazy, "仅在调用 UiLayouts.Load 时显示，适合背包、商店等界面。");
            lazy.IsCheckedChanged += (_, _) => hint.Text = lazy.IsChecked == true
                ? "保存在 UI 目录，自动添加 .lazy.ui.json 后缀。"
                : "保存在 UI 目录，自动添加 .ui.json 后缀。";
            dialog.Content = new StackPanel
            {
                Margin = new(16), Spacing = 10,
                Children = { box, lazy, hint,
                    Btn("创建布局", () => dialog.Close(box.Text?.Trim()), true) }
            };
            if (await dialog.ShowDialog<string?>(Window) is { Length: > 0 } name)
                OpenLayout(name + (lazy.IsChecked == true ? ".lazy.ui.json" : ".ui.json"), true);
        }

        void OpenLayout(string name, bool createFile = false)
        {
            try
            {
                stage.Focus();
                if (Dirty) { Notify("请先保存布局或重载，再切换文件。", true); return; }
                var next = UiDocument.LayoutPath(root, name, createFile);
                if (createFile)
                {
                    using var output = new FileStream(next, FileMode.CreateNew, FileAccess.Write);
                    output.Write("{\"Panels\":[]}"u8);
                }
                var snapshot = ReadDisk(next);
                var layout = UiDocument.Load(root, name) ?? new();
                if (snapshot != ReadDisk(next))
                    throw new IOException("文件已变更，请重新打开。");
                activeFile = name;
                path = next;
                disk = snapshot;
                editing = null;
                document = full = saved = layout;
                selected = document.Panels.FirstOrDefault()?.Id;
                undo.Clear(); redo.Clear(); collapsed.Clear();
                ToolTip.SetTip(file, path);
                Refresh();
            }
            catch (Exception ex) { Notify(ex.Message, true); }
        }

        async void PickImage()
        {
            if (Current() is not { Node.Kind: UiKind.Image } entry) return;
            try
            {
                var dir = Path.Combine(root, "UI");
                var provider = Window.StorageProvider;
                var files = await provider.OpenFilePickerAsync(new()
                {
                    Title = "选择项目 UI 目录中的 PNG",
                    SuggestedStartLocation = await provider.TryGetFolderFromPathAsync(dir),
                    FileTypeFilter = [new FilePickerFileType("PNG") { Patterns = ["*.png"] }]
                });
                if (files.FirstOrDefault()?.TryGetLocalPath() is not string path || Current()?.Node != entry.Node) return;
                var relative = Path.GetRelativePath(root, path).Replace('\\', '/');
                using var stream = UiImages.Open(root, relative, entry.Node.Slice);
                Edit(entry, entry.Node with { ImagePath = relative }, false);
            }
            catch (Exception ex) { Notify(ex.Message, true); }
        }

        void StyleMenu(Button owner)
        {
            if (interactive) { Notify("请先退出交互预览。"); return; }
            stage.Focus();
            var menu = new ContextMenu();
            void Preset(string title, string background, string heading, string body)
            {
                var chip = new Border
                {
                    Width = 15, Height = 15, CornerRadius = new(3), Background = Ink(background),
                    BorderBrush = Ink(heading), BorderThickness = new(3)
                };
                var item = new MenuItem { Header = title, Icon = chip, IsEnabled = document.Styles.Length > 0 };
                ToolTip.SetTip(item, "仅调整当前布局中的共享面板和文字颜色。Ctrl+Z 撤销。");
                item.Click += (_, _) =>
                {
                    var theme = new UiTheme(title, document.Styles.Select(style => style.Kind == UiKind.Panel
                        ? style with { Background = "#" + background }
                        : style with { Color = "#" + (style.Bold || style.FontSize >= 16 ? heading : body) }).ToArray());
                    var next = UiTheme.Apply(document, title, theme);
                    if (!next.Styles.SequenceEqual(document.Styles)) Change(next, selected);
                };
                menu.Items.Add(item);
            }

            menu.Items.Add(new MenuItem { Header = "布局主题 · 共享样式", IsEnabled = false });
            Preset("深海薄荷", "F0152736", "82E4D2", "E4F2F8");
            Preset("暮色琥珀", "F0302534", "FFBD78", "FFF0DF");
            menu.Items.Add(new Separator());
            if (Current() is not { } entry || entry.Node.Kind is not (UiKind.Panel or UiKind.Label))
            {
                menu.Items.Add(new MenuItem { Header = "选择文本或面板以编辑样式", IsEnabled = false });
                menu.Open(owner);
                return;
            }
            var node = Styled(entry.Node);
            void Option(string title, Action run)
            {
                var item = new MenuItem { Header = title };
                item.Click += (_, _) => run();
                menu.Items.Add(item);
            }
            Option("从当前外观创建共享样式", () =>
            {
                string prefix = node.Kind == UiKind.Label ? "文本" : "面板";
                int i = 1;
                string id;
                do id = $"{Path.GetFileNameWithoutExtension(activeFile)}-{prefix}{i++}";
                while (document.Styles.Any(s => s.Id == id));
                var next = ReplaceNode(entry, node with { Style = id });
                Change(next with { Styles = [..next.Styles, UiStyle.Capture(id, node)] }, node.Id);
            });
            foreach (var style in document.Styles.Where(s => s.Kind == node.Kind))
                Option((node.Style == style.Id ? "✓  " : "    ") + style.Id,
                    () => Change(ReplaceNode(entry, style.Apply(node) with { Style = style.Id }), node.Id));
            if (node.Style != null)
                Option("取消关联并保留外观", () => Change(ReplaceNode(entry, node with { Style = null }), node.Id));
            menu.Open(owner);
        }
    }
}
