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
            documents = Tool(StackIcon, "布局 ▾", "切换布局文件。运行时会合并加载主布局与 UI 目录下的布局。", () =>
            {
                if (interactive) { Notify("请先退出交互预览。"); return; }
                try
                {
                    var menu = new ContextMenu();
                    foreach (var name in UiDocument.LayoutFiles(root))
                    {
                        var item = new MenuItem { Header = (activeFile == name ? "✓  " : "    ") + name };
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
            styles = Tool(GearIcon, "样式 ▾", "选择文本或面板，创建共享样式或取消关联。", () => StyleMenu(styles));
            tools.Children.Add(documents);
            tools.Children.Add(styles);
        }

        async void NewLayout()
        {
            if (Dirty) { Notify("请先保存布局或重载，再创建文件。", true); return; }
            var dialog = new Window
            {
                Title = "新建 UI 布局", Width = 395, Height = 175, CanResize = false,
                FontFamily = Window.FontFamily, Background = Ink(Body),
                WindowStartupLocation = WindowStartupLocation.CenterOwner
            };
            var box = new TextBox { PlaceholderText = "例如 Inventory" };
            dialog.Content = new StackPanel
            {
                Margin = new(16), Spacing = 10,
                Children = { Label("文件保存到 UI 目录，自动添加 .ui.json 后缀。"), box,
                    Btn("创建布局", () => dialog.Close(box.Text?.Trim()), true) }
            };
            if (await dialog.ShowDialog<string?>(Window) is { Length: > 0 } name)
                OpenLayout(name + ".ui.json", true);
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
            if (interactive || Current() is not { } entry || entry.Node.Kind is not (UiKind.Panel or UiKind.Label))
            {
                Notify("请在编辑模式选择文本或面板。");
                return;
            }
            var menu = new ContextMenu();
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
