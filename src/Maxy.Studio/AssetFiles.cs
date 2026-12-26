using System.Diagnostics;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Maxy.Runtime;

namespace Maxy.Studio;

sealed partial class Studio
{
    sealed partial class AssetBrowser
    {
        sealed record Item(string Title, string Type, string? Path, Prefab? Definition = null)
        {
            public bool Folder => Type == "文件夹";
            public string Key => Path ?? Definition!.Kind;
            public string Hint => Path != null ? Path + "   ·   双击打开" :
                Title + "   ·   " + (Definition!.Unique ? "双击定位或创建" : "双击添加到场景");
        }

        static readonly string[] Categories = ["全部", "文件夹", "场景", "预制体", "C# 脚本", "图片", "配置", "其他"];
        static string Category(FileSystemInfo item) => item is DirectoryInfo ? Categories[1] :
            item.Extension.ToLowerInvariant() switch
            {
                ".scene" => Categories[2],
                ".prefab" => Categories[3],
                ".cs" => Categories[4],
                ".png" or ".jpg" or ".jpeg" or ".bmp" or ".webp" => Categories[5],
                ".maxy" or ".json" or ".xml" or ".csproj" => Categories[6],
                _ => Categories[7]
            };

        int category;
        bool Searching => Folder != null && (category != 0 || !string.IsNullOrWhiteSpace(filter.Text));
        CancellationTokenSource? active;
        Bitmap? image;
        bool disposed;

        public void Dispose()
        {
            disposed = true;
            active?.Cancel();
            image?.Dispose();
        }

        static bool Allowed(FileSystemInfo item) =>
            (item.Attributes & (FileAttributes.Hidden | FileAttributes.ReparsePoint | FileAttributes.System)) == 0 &&
            !item.Name.StartsWith('.') && (item is not DirectoryInfo || item.Name.ToLowerInvariant() is not ("obj" or "bin" or "sdk"));

        bool Inside(string path)
        {
            if (path.Equals(Root, StringComparison.OrdinalIgnoreCase)) return true;
            var relative = Path.GetRelativePath(Root, path);
            if (Path.IsPathRooted(relative)) return false;
            string currentPath = Root;
            foreach (var part in relative.Split(Path.DirectorySeparatorChar))
            {
                if (part is ".." or ".") return false;
                currentPath = Path.Combine(currentPath, part);
                if (!Allowed(new DirectoryInfo(currentPath))) return false;
            }
            return true;
        }

        static string FolderName(string name)
        {
            name = name.Trim();
            if (name.Length is 0 or > 100 || name[0] == '.' || name.EndsWith('.') ||
                name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                !AllowedFolderName(name))
                throw new ArgumentException("请输入有效目录名，不能使用路径、隐藏目录或保留名称。");
            return name;

            static bool AllowedFolderName(string name)
            {
                var key = name.Split('.')[0].TrimEnd().ToUpperInvariant();
                return key is not ("CON" or "AUX" or "PRN" or "NUL" or "CONIN$" or "CONOUT$") &&
                    !(key.Length == 4 && key[..3] is "COM" or "LPT" && "0123456789¹²³".Contains(key[3])) &&
                    name.ToLowerInvariant() is not ("obj" or "bin" or "sdk");
            }
        }

        void Navigate(string? path)
        {
            if (Folder != path)
            {
                history.RemoveRange(current + 1, history.Count - current - 1);
                history.Add(path);
                if (history.Count > 64) history.RemoveAt(0);
                current = history.Count - 1;
            }
            EnterFolder();
        }

        void Travel(int direction)
        {
            if ((uint)(current + direction) >= (uint)history.Count) return;
            current += direction;
            EnterFolder();
        }

        void ParentFolder()
        {
            if (Folder != null && Folder != Root) Navigate(Path.GetDirectoryName(Folder));
        }

        void EnterFolder()
        {
            Focus();
            ClosePreview();
            selected = null;
            visible = [];
            buttons.Clear();
            tiles.Children.Clear();
            filter.Text = "";
            category = 0;
            string? path = Folder;
            while (path != null && path != Root)
            {
                path = Path.GetDirectoryName(path);
                if (path != null) expanded.Add(path);
            }
            Reload();
        }

        public void Reload()
        {
            if (disposed) return;
            try
            {
                if (Folder is { } dir && (!Directory.Exists(dir) || !Inside(dir))) history[current] = Root;
                previous.IsEnabled = current > 0;
                next.IsEnabled = current < history.Count - 1;
                up.IsEnabled = Folder != null && Folder != Root;
                SourceLabel();
                BuildTree();
                crumbs.Children.Clear();
                if (Folder == null)
                    crumbs.Children.Add(Flat("内置预制体", () => Navigate(null), "双击预制体放入场景", Cube));
                else
                {
                    crumbs.Children.Add(Flat("项目文件", () => Navigate(Root), Root, FolderIcon));
                    if (Folder != Root)
                    {
                        string path = Root;
                        foreach (string part in Path.GetRelativePath(Root, Folder).Split(Path.DirectorySeparatorChar))
                        {
                            path = Path.Combine(path, part);
                            var target = path;
                            crumbs.Children.Add(VectorIcon("M3 1L8 6L3 11", Gray, 9));
                            crumbs.Children.Add(Flat(part, () => Navigate(target), path));
                        }
                    }
                }
                Dispatcher.UIThread.Post(() => pathBar.Offset = new Vector(pathBar.Extent.Width, 0), DispatcherPriority.Background);
                Search();
            }
            catch (Exception ex) { Fail(ex); }
        }

        void Fail(Exception ex) => studio.Log("项目资源   " + ex.Message, LogLevel.Error, ex.ToString());

        void BuildTree()
        {
            tree.Children.Clear();
            void Branch(string? path, string name, int depth, string glyph, bool expandable)
            {
                var b = Flat(name, () => Navigate(path), path ?? "内置预制体", glyph);
                b.HorizontalContentAlignment = HorizontalAlignment.Left;
                b.HorizontalAlignment = HorizontalAlignment.Stretch;
                b.Padding = new(3, 0);
                if (Folder == path) b.Background = Ink("345D82");
                if (path != null)
                {
                    b.PointerPressed += (_, e) =>
                    {
                        if (!e.GetCurrentPoint(b).Properties.IsRightButtonPressed) return;
                        Menu(b, new Item(name, "文件夹", path));
                        e.Handled = true;
                    };
                }
                var arrow = Flat("", () =>
                {
                    if (path != null && !expanded.Remove(path)) expanded.Add(path);
                    BuildTree();
                }, "展开或折叠");
                arrow.IsVisible = expandable;
                arrow.Content = TreeArrow(!expanded.Contains(path ?? ""));
                arrow.Padding = default;
                var line = Columns("15,*", arrow, b);
                line.Margin = new(3 + 12 * depth, 0, 0, 0);
                tree.Children.Add(line);
            }
            Branch(null, "内置预制体", 0, Cube, false);
            foreach (string favorite in favorites.Where(Directory.Exists))
                Branch(favorite, Path.GetFileName(favorite), 0, StarIcon, false);
            void Draw(DirectoryInfo dir, int depth)
            {
                DirectoryInfo[] children;
                try { children = dir.EnumerateDirectories().Where(Allowed).OrderBy(d => d.Name).ToArray(); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { children = []; }
                Branch(dir.FullName, depth == 0 ? "项目文件" : dir.Name, depth, FolderIcon, children.Length != 0);
                if (expanded.Contains(dir.FullName))
                    foreach (var child in children) Draw(child, depth + 1);
            }
            Draw(new(Root), 0);
        }

        void TypeMenu()
        {
            var menu = new ContextMenu { Placement = PlacementMode.BottomEdgeAlignedRight };
            for (int i = 0; i < Categories.Length; i++)
            {
                int k = i;
                var item = new MenuItem { Header = (category == k ? "✓  " : "    ") + Categories[k] };
                item.Click += (_, _) => { category = k; Search(); };
                menu.Items.Add(item);
            }
            menu.Open(types);
        }

        int describedCategory = -1;
        async void Search()
        {
            if (disposed) return;
            active?.Cancel();
            active = null;
            string query = filter.Text?.Trim() ?? "";
            int index = category;
            types.IsVisible = Folder != null;
            types.Background = index == 0 ? Brushes.Transparent : Ink(Blue);
            if (describedCategory != index)
            {
                describedCategory = index;
                Help(types, "筛选类型   ·   " + Categories[index], "选择类型后也会搜索子文件夹。清空关键词仍保留类型筛选，选择“" + Categories[0] + "”可取消。");
            }
            scroller.Offset = default;
            limit = 192;
            scroller.IsHitTestVisible = true;
            if (Folder is not { } dir)
            {
                visible = studio.project.Module.Prefabs.Where(p => p.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    p.Kind.Contains(query, StringComparison.OrdinalIgnoreCase)).Select(p => new Item(p.Title, "预制体", null, p)).ToArray();
                Populate();
                return;
            }
            using var request = new CancellationTokenSource();
            active = request;
            var token = request.Token;
            try
            {
                bool recursive = Searching;
                count.Text = "读取中…";
                scroller.IsHitTestVisible = false;
                if (query.Length > 0) await Task.Delay(130, token);
                var results = await Task.Run(() =>
                {
                    var files = new List<Item>();
                    var stack = new Stack<DirectoryInfo>();
                    stack.Push(new(dir));
                    while (stack.TryPop(out var folder))
                    {
                        token.ThrowIfCancellationRequested();
                        try
                        {
                            foreach (var entry in folder.EnumerateFileSystemInfos().Where(Allowed))
                            {
                                token.ThrowIfCancellationRequested();
                                if (recursive && entry is DirectoryInfo child) stack.Push(child);
                                string type = Category(entry);
                                if ((index == 0 || type == Categories[index]) &&
                                    entry.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
                                    files.Add(new(entry.Name, type, entry.FullName));
                            }
                        }
                        catch (Exception ex) when (folder.FullName != dir && ex is IOException or UnauthorizedAccessException) { }
                    }
                    return files.OrderByDescending(f => f.Folder).ThenBy(f => f.Title, StringComparer.CurrentCultureIgnoreCase).ToArray();
                }, token);
                if (token.IsCancellationRequested) return;
                visible = results;
                Populate();
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex)
            {
                if (token.IsCancellationRequested) return;
                visible = [];
                Populate();
                Fail(ex);
            }
            finally { if (active == request) { active = null; scroller.IsHitTestVisible = true; } }
        }

        void Open(Item item)
        {
            if (active != null && !item.Folder) return;
            if (item.Definition is { } prefab)
            {
                if (studio.Locked()) return;
                int index = Array.FindIndex(studio.view.Scene.Items, node => node.Kind == prefab.Kind);
                if (prefab.Unique && index >= 0)
                {
                    studio.Select([index], false);
                    studio.view.FrameSelection();
                }
                else studio.Add(prefab);
            }
            else if (item.Folder) Navigate(item.Path);
            else if (item.Type == "C# 脚本" && studio.HasCodeProject) studio.OpenSource(item.Path!);
            else if (item.Type == "预制体") studio.InstantiatePrefab(item.Path!);
            else Preview(item);
        }

        void ClosePreview()
        {
            preview.IsVisible = false;
            preview.Child = null;
            image?.Dispose();
            image = null;
        }

        void Preview(Item item)
        {
            ClosePreview();
            try
            {
                var file = new FileInfo(item.Path!);
                if (!file.Exists || !Inside(file.DirectoryName!) || !Allowed(file)) throw new IOException("请刷新目录后重试。");
                string header = file.Name + "   ·   " + file.Length.ToString("N0") + " B";
                var pane = new Grid { RowDefinitions = new("28,*") };
                var title = Label(header, Gray, 12);
                title.TextTrimming = TextTrimming.CharacterEllipsis;
                Describe(title, header);
                Put(pane, Columns("66,*", Flat("返回", ClosePreview, "返回   Esc", "M13 2L5 10L13 18"), title), 0);
                if (item.Type == "图片" && file.Length < 32 * 1024 * 1024)
                {
                    using var input = file.OpenRead();
                    image = Bitmap.DecodeToWidth(input, 840);
                    Put(pane, new Image { Source = image, Stretch = Stretch.Uniform }, 0, 1);
                }
                else
                {
                    string text = "请在资源管理器中查看原始文件。";
                    if (file.Extension.ToLowerInvariant() is ".prefab" or ".scene" or ".cs" or ".md" or ".maxy" or ".json" or ".txt" or ".log" or ".csproj" or ".xml" or ".glsl")
                    {
                        using var reader = new StreamReader(file.FullName, Encoding.UTF8, true);
                        char[] data = new char[32768];
                        int size = reader.ReadBlock(data, 0, data.Length);
                        text = new string(data, 0, size) + (reader.EndOfStream ? "" : "\n… 仅预览前 32,768 个字符");
                    }
                    Put(pane, new TextBox
                    {
                        Text = text, AcceptsReturn = true, IsReadOnly = true, FontSize = 12,
                        Foreground = Ink(White), Background = Ink(Inset), TextWrapping = TextWrapping.Wrap, BorderThickness = default
                    }, 0, 1);
                }
                preview.Child = pane;
                preview.IsVisible = true;
                Focus();
            }
            catch (Exception ex) { Fail(ex); }
        }

        void Menu(Control anchor, Item? item, bool fromToolbar = false)
        {
            var menu = new ContextMenu { Placement = fromToolbar ? PlacementMode.BottomEdgeAlignedLeft : PlacementMode.Pointer };
            void Add(string name, Action action, bool enabled = true)
            {
                var entry = new MenuItem { Header = name, IsEnabled = enabled };
                entry.Click += (_, _) => action();
                menu.Items.Add(entry);
            }
            if (item != null)
            {
                Add(item.Folder ? "打开文件夹" : item.Type switch
                {
                    "预制体" => "放入场景",
                    "C# 脚本" when studio.HasCodeProject => "在 Rider 中打开",
                    _ => "预览文件"
                }, () => Open(item));
                if (item.Path != null && item.Type is "C# 脚本" or "预制体") Add("预览源码", () => Preview(item));
            }
            var dir = item is { Folder: true } ? item.Path! : Folder ?? Root;
            var path = item?.Path ?? dir;
            if (item?.Definition == null)
            {
                if (item != null) menu.Items.Add(new Separator());
                if (dir != Root && (item == null || item.Folder))
                    Add(favorites.Contains(dir) ? "从本次收藏移除" : "收藏文件夹", () =>
                    {
                        if (!favorites.Remove(dir)) favorites.Add(dir);
                        BuildTree();
                    });
                if (item == null || item.Folder)
                    Add(dir == Root ? "新建文件夹（项目根目录）…" : "新建文件夹…", () => NewFolder(dir));
                if (item == null && studio.HasCodeProject) Add("新建 C# 脚本…", studio.CreateBehaviour);
                if (item == null) Add("选中对象另存为预制体…", studio.SavePrefab, studio.view.Selection.Count == 1 && studio.view.Game == null);
                Add("在资源管理器中显示", () =>
                {
                    try
                    {
                        var start = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
                        if (File.Exists(path)) start.ArgumentList.Add("/select,");
                        start.ArgumentList.Add(path);
                        using var process = Process.Start(start);
                    }
                    catch (Exception ex) { Fail(ex); }
                });
                Add("复制项目相对路径", () => CopyPath(Path.GetRelativePath(Root, path)));
                Add("复制完整路径", () => CopyPath(path));
            }
            menu.Items.Add(new Separator());
            Add("刷新    Ctrl+R", Reload);
            menu.Open(anchor);
        }

        async void CopyPath(string path)
        {
            try
            {
                var clipboard = studio.Clipboard ?? throw new InvalidOperationException("剪贴板不可用");
                await clipboard.SetTextAsync(path);
            }
            catch (Exception ex) { Fail(ex); }
        }

        string CreateFolder(string dir, string input)
        {
            string name = FolderName(input);
            if (!Inside(dir) || !Directory.Exists(dir)) throw new IOException("父目录已失效，请刷新。");
            var path = Path.Join(dir, name);
            if (Directory.Exists(path) || File.Exists(path)) throw new IOException("此名称已存在，请换一个名称。");
            Directory.CreateDirectory(path);
            return path;
        }

        async void NewFolder(string dir)
        {
            var dialog = new Window
            {
                Title = "新建文件夹", FontFamily = studio.FontFamily, Icon = studio.Icon,
                Width = 390, SizeToContent = SizeToContent.Height, CanResize = false, ShowInTaskbar = false,
                Background = Ink(PanelColor), WindowStartupLocation = WindowStartupLocation.CenterOwner
            };
            var body = new StackPanel { Margin = new(18), Spacing = 12 };
            var field = new TextBox { Text = "新建文件夹", MaxLength = 100, FontSize = 13, Background = Ink(Inset) };
            var note = Label("位置   " + (dir == Root ? "项目文件" : Path.GetRelativePath(Root, dir)), Gray, 12);
            note.TextWrapping = TextWrapping.Wrap;
            var actions = Row();
            actions.HorizontalAlignment = HorizontalAlignment.Right;
            void Create()
            {
                try
                {
                    var path = CreateFolder(dir, field.Text ?? "");
                    dialog.Close();
                    Navigate(dir);
                    selected = path;
                }
                catch (Exception ex) { note.Foreground = Ink("F5C47C"); note.Text = ex.Message; }
            }
            actions.Children.Add(Btn("取消", () => dialog.Close()));
            actions.Children.Add(Btn("创建", Create, true));
            body.Children.Add(field);
            body.Children.Add(note);
            body.Children.Add(actions);
            dialog.Content = body;
            dialog.Opened += (_, _) => { field.Focus(); field.SelectAll(); };
            dialog.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter) { e.Handled = true; Create(); }
                if (e.Key == Key.Escape) { e.Handled = true; dialog.Close(); }
            };
            await dialog.ShowDialog(TopLevel.GetTopLevel(this) as Window ?? studio);
        }
    }
}
