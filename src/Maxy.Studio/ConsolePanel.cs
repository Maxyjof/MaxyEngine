using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;

namespace Maxy.Studio;

sealed partial class Studio
{
    void OpenConsole()
    {
        if (consoleWindow == null)
        {
            var window = new Window
            {
                Title = "控制台   ·   " + project.Name, Icon = Icon, FontFamily = FontFamily,
                Width = 900, Height = 470, MinWidth = 440, MinHeight = 260,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = Ink(PanelColor), ShowInTaskbar = false
            };
            consoleWindow = window;
            window.Content = BuildConsole(window);
            window.KeyDown += (_, e) => { if (!e.Handled && e.Key == Key.Escape) window.Close(); };
            window.Closed += (_, _) => consoleWindow = null;
            window.Show(this);
        }
        else
        {
            if (consoleWindow.WindowState == WindowState.Minimized) consoleWindow.WindowState = WindowState.Normal;
            consoleWindow.Activate();
        }
        RefreshConsole();
    }

    Control BuildConsole(Window? floating = null)
    {
        var panel = new Grid { Background = Ink("313234"), ClipToBounds = true, RowDefinitions = new("27,0,*,0,0") };
        var actions = Row(1);
        var filters = Row(1);
        var search = new TextBox { FontSize = 12, MinWidth = 0, Foreground = Ink(White), Tag = "Log.Search" };
        var field = SearchField(search, "搜索日志");
        Help(search, "搜索日志", "在消息、详情和来源文件中搜索。在日志列表按 Ctrl+F 开始搜索，按 Esc 清空关键词。");
        field.Margin = new(4, 2);
        var toolbar = Columns("Auto,*,Auto", actions, field, filters);
        toolbar.Margin = new(3, 0);
        Put(panel, Box(toolbar, "414244", 0), 0);
        var list = new ListBox
        {
            Background = Brushes.Transparent, BorderThickness = default, Padding = default,
            AutoScrollToSelectedItem = false, Tag = "Log.List",
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        var style = new Style(x => x.OfType<ListBoxItem>());
        style.Setters.Add(new Setter(TemplatedControl.PaddingProperty, new Thickness(0)));
        style.Setters.Add(new Setter(Layoutable.MinHeightProperty, 0d));
        style.Setters.Add(new Setter(Layoutable.MarginProperty, new Thickness(0)));
        style.Setters.Add(new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(0)));
        style.Setters.Add(new Setter(ContentControl.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
        list.Styles.Add(style);
        var empty = Label("", "ADB2B8", 12);
        empty.HorizontalAlignment = HorizontalAlignment.Center;
        empty.IsHitTestVisible = false;
        Put(panel, new Grid { Children = { list, empty } }, 0, 2);

        var detail = new TextBox
        {
            IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Tag = "Log.Detail",
            Background = Brushes.Transparent, BorderThickness = default, Padding = new(8, 4),
            Foreground = Ink("DEE2E7"), FontSize = 12, MinHeight = 0
        };
        ScrollViewer.SetVerticalScrollBarVisibility(detail, ScrollBarVisibility.Auto);
        var splitter = new GridSplitter { ResizeDirection = GridResizeDirection.Rows, ResizeBehavior = GridResizeBehavior.PreviousAndNext,
            HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch, Background = Ink("202123") };
        Put(panel, splitter, 0, 3);
        Put(panel, Box(detail, "292B2E", 0), 0, 4);
        bool narrow = false, updating = false, showDetail = false;
        double detailHeight = floating == null ? 75 : 125;
        var countLabels = new TextBlock[3];
        var levelLabels = new TextBlock[3];
        var toggles = new Button[3];
        Button Tool(StackPanel host, string tag, string title, string tip, Action run)
        {
            var button = Btn(title, run);
            button.Tag = "Log." + tag;
            button.Padding = new(6, 0);
            button.MinWidth = button.MinHeight = 0;
            button.Height = 22;
            button.Background = Brushes.Transparent;
            button.BorderThickness = default;
            Describe(button, tip);
            host.Children.Add(button);
            return button;
        }
        void Change(Action update) { update(); RefreshConsole(); }
        Tool(actions, "Clear", "清空", "清空全部日志", ClearConsole);
        var collapse = Tool(actions, "Collapse", "折叠", "合并同级别、同来源的重复记录", () => Change(() => collapseLogs = !collapseLogs));
        var onPlay = Tool(actions, "Play", "运行时清空", "进入试玩前清空控制台", () => Change(() => clearOnPlay = !clearOnPlay));
        var onError = Tool(actions, "Pause", "错误暂停", "脚本报告错误时暂停试玩", () => Change(() => pauseOnError = !pauseOnError));
        var more = Tool(actions, "Options", "", "控制台选项", () => { });
        const string collapseHelp = "合并级别、正文、详情、来源位置和关联对象均相同的记录。关闭后可再次看到每条记录。";
        const string playHelp = "每次开始试玩时清空所有级别的日志，包括筛选隐藏的记录。";
        const string errorHelp = "试玩脚本报告错误时，在当前模拟步结束后暂停，便于检查对象状态。";
        Help(collapse, "折叠重复日志", collapseHelp);
        Help(onPlay, "运行时清空", playHelp);
        Help(onError, "错误暂停", errorHelp);
        Help(more, "控制台选项", "设置时间显示、自动跟随和错误暂停，也可重置筛选或复制筛选结果。");
        more.Content = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 2,
            Children =
            {
                new Border { Width = 3, Height = 3, Background = Ink(White), CornerRadius = new(2) },
                new Border { Width = 3, Height = 3, Background = Ink(White), CornerRadius = new(2) },
                new Border { Width = 3, Height = 3, Background = Ink(White), CornerRadius = new(2) }
            }
        };
        more.Click += (_, _) =>
        {
            var menu = new ContextMenu();
            void Option(string title, string explanation, bool enabled, Action action)
            {
                var item = new MenuItem { Header = (enabled ? "✓  " : "    ") + title };
                Help(item, title, explanation);
                item.Click += (_, _) => Change(action);
                menu.Items.Add(item);
            }
            Option("折叠重复日志", collapseHelp, collapseLogs, () => collapseLogs = !collapseLogs);
            Option("运行时清空", playHelp, clearOnPlay, () => clearOnPlay = !clearOnPlay);
            Option("错误暂停", errorHelp, pauseOnError, () => pauseOnError = !pauseOnError);
            Option("显示时间", "在日志列表中显示每条消息的记录时间。", showTime, () => showTime = !showTime);
            Option("跟随最新消息", "新消息出现时自动滚动到列表末尾。查看较早的日志时可关闭。", followLog, () => followLog = !followLog);
            var reset = new MenuItem { Header = "重置筛选" };
            Help(reset, "重置筛选", "清空搜索关键词并显示所有级别，保留折叠设置。");
            reset.Click += (_, _) => Change(() => { Array.Fill(levelEnabled, true); consoleQuery = ""; });
            menu.Items.Add(reset);
            var copyVisible = new MenuItem { Header = "复制筛选结果", IsEnabled = list.ItemCount != 0 };
            Help(copyVisible, "复制筛选结果", "将当前筛选出的日志复制到剪贴板。");
            copyVisible.Click += (_, _) => Copy(true);
            menu.Items.Add(copyVisible);
            menu.Open(more);
        };
        for (int i = 0; i < 3; i++)
        {
            int k = i;
            var button = Tool(filters, ((LogLevel)i).ToString(), "", "显示或隐藏" + levelNames[i] + "消息",
                () => Change(() => levelEnabled[k] = !levelEnabled[k]));
            countLabels[i] = Label("0", White, 11, true);
            levelLabels[i] = Label(levelNames[i], levelColors[i], 11);
            button.Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4,
                Children = { SeverityIcon(i, 13), levelLabels[i], countLabels[i] } };
            toggles[i] = button;
        }
        var expand = Tool(filters, "Expand", "", "独立控制台   Ctrl+Shift+C", OpenConsole);
        Help(expand, "独立控制台", "按 Ctrl+Shift+C 打开独立窗口，与停靠面板共享日志和筛选条件。");
        expand.Content = VectorIcon(ExpandConsoleIcon, White, 13);
        void LayoutDetail(bool visible)
        {
            visible &= panel.Bounds.Height >= 123;
            if (showDetail == visible)
            {
                if (visible && panel.RowDefinitions[4].ActualHeight > panel.Bounds.Height * .55)
                    panel.RowDefinitions[4].Height = new GridLength(panel.Bounds.Height * .4);
                return;
            }
            if (showDetail) detailHeight = Math.Max(46, detail.Bounds.Height);
            showDetail = visible;
            panel.RowDefinitions[3].Height = new GridLength(visible ? 3 : 0);
            panel.RowDefinitions[4].Height = new GridLength(visible ? Math.Min(detailHeight, panel.Bounds.Height * .36) : 0);
            detail.IsVisible = splitter.IsVisible = visible;
        }
        void Details()
        {
            var row = list.SelectedItem as LogRow;
            LayoutDetail(row != null);
            var text = "";
            if (row?.Entry is { } e)
            {
                string info = e.FullText;
                if (e.File is { Length: > 0 } path && Path.IsPathFullyQualified(path))
                {
                    var relative = Path.GetRelativePath(project.Root, path);
                    if (!Path.IsPathRooted(relative) && !relative.StartsWith(".."))
                        info = info.Replace(path, relative, StringComparison.OrdinalIgnoreCase);
                }
                text = (narrow ? "" : $"[{e.Time:HH:mm:ss.fff}]   ") + levelNames[(int)e.Level] + "   " + info;
            }
            if (detail.Text != text) { detail.Text = text; detail.CaretIndex = 0; }
        }
        async void Copy(bool visible = false)
        {
            string? text = visible ? string.Join(Environment.NewLine, FilterConsole().Rows.Select(r =>
                $"[{r.Entry.Time:HH:mm:ss.fff}] {levelNames[(int)r.Entry.Level]} " +
                (r.Count > 1 ? $"×{r.Count} " : "") + r.Entry.FullText)) : (list.SelectedItem as LogRow)?.Entry.FullText;
            if (string.IsNullOrEmpty(text)) return;
            try
            {
                var clipboard = (floating ?? this).Clipboard ?? throw new InvalidOperationException("剪贴板不可用");
                await clipboard.SetTextAsync(text);
            }
            catch (Exception ex) { Log(ex.Message, LogLevel.Error, ex.ToString()); }
        }
        void OpenRow()
        {
            if (list.SelectedItem is not LogRow row) return;
            var e = row.Entry;
            if (e.File is { Length: > 0 } file && File.Exists(file)) OpenDiagnostic(file, e.Line, e.Column);
            else if (floating == null) OpenConsole();
        }
        list.SelectionChanged += (_, _) =>
        {
            if (updating) return;
            consoleSelected = (list.SelectedItem as LogRow)?.Entry.Id ?? 0;
            Details();
        };
        list.DoubleTapped += (_, _) => OpenRow();
        list.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                list.SelectedIndex = -1;
                followLog = true;
                RefreshConsole();
            }
            else if (e.Key == Key.F && e.KeyModifiers == KeyModifiers.Control) { search.Focus(); search.SelectAll(); }
            else if (e.Key == Key.C && e.KeyModifiers == KeyModifiers.Control) Copy();
            else if (e.Key == Key.F && e.KeyModifiers == KeyModifiers.None && list.SelectedItem is LogRow selected)
                LocateConsoleEntity(selected.Entry);
            else if (e.Key == Key.Enter) OpenRow();
            else return;
            e.Handled = true;
        };
        var copy = new MenuItem { Header = "复制完整消息    Ctrl+C" };
        copy.Click += (_, _) => Copy();
        var open = new MenuItem { Header = "打开来源或详情    Enter" };
        open.Click += (_, _) => OpenRow();
        var locate = new MenuItem { Header = "聚焦来源对象    F" };
        locate.Click += (_, _) => { if (list.SelectedItem is LogRow r) LocateConsoleEntity(r.Entry); };
        list.ContextMenu = new ContextMenu { Items = { copy, open, locate } };
        list.ContextMenu.Opening += (_, _) =>
        {
            locate.IsEnabled = list.SelectedItem is LogRow row && row.Entry.EntityId is Guid id &&
                view.Scene.Items.Any(n => n.Id == id);
            copy.IsEnabled = open.IsEnabled = list.SelectedItem != null;
        };
        list.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.GetCurrentPoint(list).Properties.IsRightButtonPressed && e.Source is Control { DataContext: LogRow r }) list.SelectedItem = r;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        search.TextChanged += (_, _) =>
        {
            if (!updating && (search.Text ?? "") != consoleQuery) Change(() => consoleQuery = search.Text ?? "");
        };
        search.KeyDown += (_, e) => { if (e.Key == Key.Escape) { search.Text = ""; e.Handled = true; } };

        Control Line(LogRow row)
        {
            var entry = row.Entry;
            int k = (int)entry.Level;
            var time = Label(entry.Time.ToString("HH:mm:ss"), "B1B6BE", 11);
            var text = Label(entry.Message.ReplaceLineEndings(" "), k == 0 ? "D5E4F3" : levelColors[k], 12);
            text.TextTrimming = TextTrimming.CharacterEllipsis;
            string badge = row.Count > 1 ? row.Count.ToString() : "";
            var repeat = Box(Label(badge, White, 11, true), "535961", 0, 8);
            repeat.Padding = new(6, 0); repeat.Height = 17; repeat.IsVisible = badge.Length > 0;
            bool stamp = showTime && !narrow;
            time.IsVisible = stamp;
            var line = Columns(stamp ? "26,62,*,Auto" : "23,0,*,Auto", SeverityIcon(k), time, text, repeat);
            line.AttachedToVisualTree += (_, _) =>
            {
                if (line.FindAncestorOfType<ListBoxItem>() is not { } item) return;
                void Highlight() => text.Foreground = Ink(item.IsSelected ? "FFFFFF" : k == 0 ? "D5E4F3" : levelColors[k]);
                void Changed(object? sender, AvaloniaPropertyChangedEventArgs args)
                {
                    if (args.Property == ListBoxItem.IsSelectedProperty) Highlight();
                }
                Highlight();
                item.PropertyChanged += Changed;
                void Detach(object? sender, VisualTreeAttachmentEventArgs args)
                {
                    item.PropertyChanged -= Changed;
                    line.DetachedFromVisualTree -= Detach;
                }
                line.DetachedFromVisualTree += Detach;
            };
            var box = Box(line, "00FFFFFF", 0);
            box.Height = narrow ? 27 : 26;
            box.Padding = new(4, 0, 8, 0);
            box.BorderBrush = Ink("252628");
            box.BorderThickness = new(0, 0, 0, 1);
            var tooltip = entry.FullText;
            ToolTip.SetTip(box, tooltip.Length > 600 ? tooltip[..600] + "…" : tooltip);
            return box;
        }
        void RenderLog()
        {
            if (!panel.IsEffectivelyVisible || updating) return;
            updating = true;
            try
            {
                if ((search.Text ?? "") != consoleQuery) search.Text = consoleQuery;
                var (rows, counts) = FilterConsole();
                for (int i = 0; i < 3; i++)
                {
                    toggles[i].Opacity = levelEnabled[i] ? 1 : .48;
                    toggles[i].Background = Ink(levelEnabled[i] ? "303338" : "454648");
                    countLabels[i].Text = narrow && counts[i] > 99 ? "99+" : counts[i].ToString();
                    Describe(toggles[i], $"{levelNames[i]}  {counts[i]} 条   ·   点击{(levelEnabled[i] ? "隐藏" : "显示")}。计数包含匹配搜索条件的所有重复记录。");
                }
                collapse.Background = collapseLogs ? Ink(Blue) : Brushes.Transparent;
                onPlay.Background = clearOnPlay ? Ink(Blue) : Brushes.Transparent;
                onError.Background = pauseOnError ? Ink(Blue) : Brushes.Transparent;
                empty.Text = entries.Count == 0 ? "暂无日志" : "没有匹配的日志";
                empty.IsVisible = rows.Count == 0;
                var selected = rows.FindIndex(r => r.Entry.Id == consoleSelected);
                var scroll = list.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
                var offset = scroll?.Offset ?? default;
                list.ItemsSource = rows;
                list.SelectedIndex = selected;
                Details();
                if (!followLog && scroll != null) scroll.Offset = offset;
                if (rows.Count > 0 && (selected >= 0 || followLog))
                    list.ScrollIntoView(selected >= 0 ? selected : rows.Count - 1);
            }
            finally { updating = false; }
        }
        list.ItemTemplate = new FuncDataTemplate<LogRow>((r, _) => r == null ? null : Line(r));
        panel.SizeChanged += (_, _) =>
        {
            double w = panel.Bounds.Width;
            narrow = w < 395;
            bool compact = w < 645;
            onPlay.IsVisible = onError.IsVisible = !compact;
            expand.IsVisible = !narrow && floating == null;
            collapse.IsVisible = !narrow || w >= 256;
            foreach (var label in levelLabels) label.IsVisible = w >= 755;
            foreach (var b in toggles) b.Padding = new(narrow ? 3 : 7, 0);
            if (narrow && field.Parent == toolbar)
            {
                toolbar.Children.Remove(field);
                Put(panel, field, 0, 1);
            }
            else if (!narrow && field.Parent == panel)
            {
                panel.Children.Remove(field);
                Put(toolbar, field, 1);
            }
            panel.RowDefinitions[1].Height = new GridLength(narrow ? 25 : 0);
            RenderLog();
        };
        renderConsole += RenderLog;
        if (floating != null) floating.Closed += (_, _) => renderConsole -= RenderLog;
        return panel;
    }
}
