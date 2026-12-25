using System.Diagnostics;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Maxy.Runtime;

namespace Maxy.Studio;

sealed partial class Studio
{
    readonly Dictionary<string, WriteableBitmap> assetPreviews = [];
    readonly Queue<(string Time, string Text)> logHistory = new();
    Action? refreshLog;

    WriteableBitmap AssetPreview(string kind)
    {
        if (!assetPreviews.TryGetValue(kind, out var bitmap))
            assetPreviews.Add(kind, bitmap = view.Preview(kind));
        return bitmap;
    }

    void DisposeAssets()
    {
        refreshLog = null;
        foreach (var bitmap in assetPreviews.Values) bitmap.Dispose();
        assetPreviews.Clear();
    }

    void Log(string message)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => Log(message));
            return;
        }
        status.Text = message.ReplaceLineEndings(" ");
        logHistory.Enqueue((DateTime.Now.ToString("HH:mm:ss"), message));
        if (logHistory.Count > 200) logHistory.Dequeue();
        refreshLog?.Invoke();
    }

    Control Assets()
    {
        var panel = new Grid { RowDefinitions = new("37,*"), Background = Ink("20222A"), ClipToBounds = true };
        var tabs = Row(1);
        var actions = Row(5);
        var body = new Border { ClipToBounds = true, Padding = new(9, 6, 9, 7) };
        Grid.SetRow(body, 1);
        var bar = Columns("*,Auto",
            new ScrollViewer
            {
                Content = tabs, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
            }, actions);
        var heading = Box(bar, "242731", 0);
        heading.Padding = new Thickness(7, 0);
        panel.Children.Add(heading);
        panel.Children.Add(body);
        string folder = project.Root;
        var prefabs = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var definition in project.Module.Prefabs)
        {
            var tile = Btn("", () =>
            {
                if (view.Game != null) { Log("停止运行后再编辑场景"); return; }
                if (definition.Unique)
                {
                    int index = Array.FindIndex(view.Scene.Items, item => item.Kind == definition.Kind);
                    if (index >= 0)
                    {
                        view.SelectMany?.Invoke([index], false);
                        view.FrameSelection();
                        return;
                    }
                }
                Add(definition);
            });
            var name = Label(definition.Title, "D8DDEB", 12);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            name.MaxWidth = 79;
            name.HorizontalAlignment = HorizontalAlignment.Center;
            var image = new Image { Source = AssetPreview(definition.Kind), Width = 67, Height = 67 };
            tile.Content = new StackPanel { Spacing = 3, Children = { image, name } };
            tile.Width = 86;
            tile.Height = 99;
            tile.Margin = new Thickness(0, 1, 8, 7);
            tile.Padding = new Thickness(4, 3, 4, 6);
            tile.Background = Ink("282B36");
            tile.BorderBrush = Ink("3A3E4D");
            tile.BorderThickness = new Thickness(1);
            ToolTip.SetTip(tile, definition.Title + "   /   " + definition.Kind +
                (definition.Unique ? "   ·   定位或创建唯一对象" : "   ·   单击添加到场景"));
            prefabs.Children.Add(tile);
        }

        var prefabScroll = new ScrollViewer { Content = prefabs };
        var logScroll = new ScrollViewer();
        var lines = new StackPanel { Spacing = 3 };
        logScroll.Content = lines;
        void ClearLog()
        {
            logHistory.Clear();
            status.Text = "控制台已清空";
            refreshLog?.Invoke();
        }
        void History()
        {
            lines.Children.Clear();
            if (logHistory.Count == 0) lines.Children.Add(Label("暂无运行记录", "939AAD", 12));
            foreach (var entry in logHistory)
            {
                var text = Label(entry.Text, "D4DAEA", 12);
                text.TextWrapping = TextWrapping.Wrap;
                var line = Columns("76,*", Label(entry.Time, "90ABFF", 12), text);
                lines.Children.Add(line);
            }
            Dispatcher.UIThread.Post(() => logScroll.ScrollToEnd(), DispatcherPriority.Background);
        }
        refreshLog = () => { if (body.Child == logScroll) History(); };

        void FolderInExplorer()
        {
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = false, ArgumentList = { folder } });
            }
            catch (Exception ex) { Log("打开目录失败   " + ex.Message); }
        }
        void ShowFile(FileInfo file)
        {
            try
            {
                var ext = file.Extension.ToLowerInvariant();
                string header = file.Name + "   ·   " + file.Length.ToString("N0") + " B";
                var pane = new Grid { RowDefinitions = new("30,*") };
                pane.Children.Add(Columns("78,*", Btn("‹  返回", Files), Label(header, "A8B4D4", 12)));
                var source = "二进制或未知格式。可在目录中查看原始文件。";
                if (ext is ".scene" or ".cs" or ".md" or ".maxy" or ".json" or ".txt" or ".log" or ".csproj" or ".xml" or ".glsl")
                {
                    using var reader = new StreamReader(file.FullName, Encoding.UTF8, true);
                    char[] text = new char[32768];
                    int size = reader.ReadBlock(text, 0, text.Length);
                    source = new string(text, 0, size) + (reader.EndOfStream ? "" : "\n… 仅预览前 32,768 个字符");
                }
                var preview = new TextBox
                {
                    Text = source, AcceptsReturn = true, IsReadOnly = true,
                    FontSize = 12, Foreground = Ink("CCD6ED"), Background = Ink("181A21"),
                    TextWrapping = TextWrapping.Wrap, BorderThickness = new Thickness(0)
                };
                Grid.SetRow(preview, 1);
                pane.Children.Add(preview);
                body.Child = pane;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log("读取文件失败   " + ex.Message);
            }
        }
        void Files()
        {
            var rows = new StackPanel { Spacing = 1 };
            body.Child = new ScrollViewer { Content = rows };
            var path = Label(project.Name + (folder == project.Root ? "" : "  /  " + Path.GetRelativePath(project.Root, folder)),
                "90ABFF", 12);
            path.TextTrimming = TextTrimming.CharacterEllipsis;
            ToolTip.SetTip(path, folder);
            var up = Btn("↑  上一级", () => { folder = Path.GetDirectoryName(folder) ?? project.Root; Files(); });
            up.IsEnabled = folder != project.Root;
            rows.Children.Add(Columns("83,8,*,60", up, new Border(), path, Btn("刷新", Files)));
            try
            {
                var files = new DirectoryInfo(folder).EnumerateFileSystemInfos()
                    .Where(e => (e.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Hidden)) == 0)
                    .OrderBy(e => e is not DirectoryInfo)
                    .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase);
                foreach (var file in files)
                {
                    var directory = file is DirectoryInfo;
                    var row = Btn("", () =>
                    {
                        if ((file.Attributes & FileAttributes.ReparsePoint) != 0) return;
                        if (directory) { folder = file.FullName; Files(); }
                        else ShowFile((FileInfo)file);
                    });
                    var label = Label(file.Name, "D7DCEA", 12);
                    label.TextTrimming = TextTrimming.CharacterEllipsis;
                    var type = directory ? "目录" : file.Extension.TrimStart('.').ToUpperInvariant();
                    row.Content = Columns("68,*", Label(type, directory ? "FFC66C" : "95ACF8", 11, true), label);
                    row.Background = Brushes.Transparent;
                    row.HorizontalAlignment = row.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                    row.Padding = new Thickness(6, 4);
                    ToolTip.SetTip(row, file.FullName);
                    rows.Children.Add(row);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                rows.Children.Add(Label("无法读取目录", "F194A0", 12));
                Log("读取目录失败   " + ex.Message);
            }
        }
        string[] names = ["预制体", "项目文件", "控制台"];
        var buttons = new Button[names.Length];
        void Switch(int index)
        {
            for (int i = 0; i < buttons.Length; i++)
            {
                buttons[i].Background = i == index ? Ink("34405E") : Brushes.Transparent;
                buttons[i].Foreground = i == index ? Ink("DDE6FF") : Ink("AAB2C6");
            }
            actions.Children.Clear();
            if (index == 0)
            {
                body.Child = prefabScroll;
            }
            else if (index == 1)
            {
                Files();
                var open = Btn("↗", FolderInExplorer);
                open.Padding = new(7, 4);
                ToolTip.SetTip(open, "在文件资源管理器中打开目录");
                actions.Children.Add(open);
            }
            else
            {
                body.Child = logScroll;
                var clear = Btn("清空", ClearLog);
                clear.Padding = new(4, 4);
                actions.Children.Add(clear);
                History();
            }
        }
        for (int i = 0; i < names.Length; i++)
        {
            int id = i;
            var tab = buttons[i] = Btn(names[i], () => Switch(id));
            tab.Padding = new(6, 4);
            tabs.Children.Add(tab);
        }
        Switch(0);
        return panel;
    }
}
