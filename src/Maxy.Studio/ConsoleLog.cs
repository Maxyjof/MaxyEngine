using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Maxy.Studio;

enum LogLevel { Info, Warning, Error }

sealed record ConsoleEntry(long Id, DateTime Time, LogLevel Level, string Message, string? Detail,
    string? File, int Line, int Column, Guid? EntityId)
{
    public string Location => string.IsNullOrEmpty(File) ? "" :
        File + (Line <= 0 ? "" : $"({Line}" + (Column > 0 ? $",{Column}" : "") + ")");
    public string FullText => string.Join(Environment.NewLine, new[] { Message, Detail, Location }
        .Where(s => !string.IsNullOrWhiteSpace(s)).Distinct());
    public bool Matches(string query) => query.Length == 0 ||
        Message.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        Detail?.Contains(query, StringComparison.OrdinalIgnoreCase) == true ||
        File?.Contains(query, StringComparison.OrdinalIgnoreCase) == true;
}

sealed partial class Studio
{
    const string ConsoleIcon = "M1 2H19V18H1Z M5 7L8 10L5 13 M11 13H15";
    const string ExpandConsoleIcon = "M3 8V3H8 M12 3H17V8 M17 12V17H12 M8 17H3V12";
    static readonly string[] levelNames = ["普通", "警告", "错误"];
    static readonly string[] levelColors = ["A3C9EF", "F2C364", "FF8983"];
    static readonly string[] levelShapes = [
        "M10 1 A9 9 0 1 1 9.99 1 M10 8V15 M10 5V6",
        "M10 1L19 17H1Z M10 6V12 M10 13.5V15",
        "M6 1H14L19 6V14L14 19H6L1 14V6Z M6 6L14 14 M14 6L6 14"];
    static Control SeverityIcon(int i, int size = 14) => VectorIcon(levelShapes[i], levelColors[i], size);
    readonly List<ConsoleEntry> entries = new(2001);
    readonly bool[] levelEnabled = [true, true, true];
    long nextEntry, consoleSelected;
    string consoleQuery = "";
    bool collapseLogs, clearOnPlay, pauseOnError, showTime = true, followLog = true;
    bool logPending, pauseRequested;
    double nextConsolePaint;
    Action? renderConsole, showConsoleTab;
    Window? consoleWindow;
    readonly Border statusIcon = new() { Margin = new(7, 0, 5, 0) };
    readonly TextBlock[] totals = [Label("", Gray, 11), Label("", Gray, 11), Label("", Gray, 11)];
    readonly int[] severityTotals = new int[3];

    void OnScriptLog(Maxy.ScriptLog e)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => OnScriptLog(e));
            return;
        }
        var detail = $"{e.EntityName}   ·   {e.Component}.{e.Member}()" +
            (e.Detail.Length == 0 ? "" : Environment.NewLine + e.Detail);
        Log(e.Message, e.Level switch { ScriptLogLevel.Error => LogLevel.Error,
            ScriptLogLevel.Warning => LogLevel.Warning, _ => LogLevel.Info }, detail, e.File, e.Line, entity: e.EntityId);
        if (e.Level == ScriptLogLevel.Error && pauseOnError && !paused) pauseRequested = true;
    }

    void Log(string message, LogLevel level = LogLevel.Info, string? detail = null, string? file = null, int line = 0, int column = 0, Guid? entity = null)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => Log(message, level, detail, file, line, column, entity));
            return;
        }
        if (entries.Count == 2000)
        {
            severityTotals[(int)entries[0].Level]--;
            entries.RemoveAt(0);
        }
        entries.Add(new(++nextEntry, DateTime.Now, level, message, detail, file, line, column, entity));
        severityTotals[(int)level]++;
        status.Text = message.ReplaceLineEndings(" ");
        logPending = true;
    }

    void ClearConsole()
    {
        entries.Clear();
        Array.Clear(severityTotals);
        consoleSelected = 0;
        status.Text = "控制台已清空";
        RefreshConsole();
    }

    sealed record LogRow(ConsoleEntry Entry, int Count);
    (List<LogRow> Rows, int[] Counts) FilterConsole()
    {
        var query = consoleQuery.Trim();
        var counts = new int[3];
        var rows = new List<LogRow>();
        var groups = new Dictionary<(LogLevel, string, string?, string?, int, int, Guid?), int>();
        foreach (var e in entries)
        {
            if (!e.Matches(query)) continue;
            counts[(int)e.Level]++;
            if (!levelEnabled[(int)e.Level]) continue;
            if (collapseLogs)
            {
                var key = (e.Level, e.Message, e.Detail, e.File, e.Line, e.Column, e.EntityId);
                if (groups.TryGetValue(key, out int index))
                {
                    var r = rows[index];
                    rows[index] = r with { Count = r.Count + 1 };
                    if (consoleSelected == e.Id) consoleSelected = r.Entry.Id;
                    continue;
                }
                groups.Add(key, rows.Count);
            }
            rows.Add(new(e, 1));
        }
        return (rows, counts);
    }

    bool LocateConsoleEntity(ConsoleEntry entry)
    {
        if (entry.EntityId is not Guid id) return false;
        int index = Array.FindIndex(view.Scene.Items, node => node.Id == id);
        if (index < 0) return false;
        CommitInspectorEdit();
        Select([index], false);
        ShowView(false);
        view.FrameSelection();
        return true;
    }

    void RefreshConsole()
    {
        logPending = false;
        int level = (int)(entries.LastOrDefault()?.Level ?? LogLevel.Info);
        if (statusIcon.Tag is not int previous || previous != level)
        {
            statusIcon.Child = SeverityIcon(level, 13);
            statusIcon.Tag = level;
            status.Foreground = Ink(level == 0 ? "CED2D7" : levelColors[level]);
        }
        for (int i = 0; i < 3; i++) totals[i].Text = severityTotals[i].ToString();
        renderConsole?.Invoke();
    }

    Control StatusBar()
    {
        var message = Columns("Auto,*", statusIcon, status);
        message.Cursor = new Cursor(StandardCursorType.Hand);
        ToolTip.SetTip(message, "打开控制台   Ctrl+Shift+C");
        message.PointerPressed += (_, _) => OpenConsole();
        var counts = Row(1);
        for (int i = 0; i < 3; i++)
        {
            int k = i;
            var button = Btn("", () =>
            {
                consoleQuery = "";
                for (int j = 0; j < 3; j++) levelEnabled[j] = j == k;
                OpenConsole();
            });
            button.Padding = new(5, 0);
            button.Background = Brushes.Transparent;
            button.MinHeight = 0; button.Height = 20;
            button.Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5,
                Children = { SeverityIcon(i, 12), totals[i] } };
            Help(button, levelNames[i] + "消息总数", "点击清空搜索条件并打开控制台，仅显示该级别的消息。");
            counts.Children.Add(button);
        }
        counts.Children.Add(Divider());
        Help(stats, "主视图绘制统计", "依次显示渲染分辨率、三角形数和绘制耗时。显示“缓存”时复用上次绘制的图像。");
        stats.Margin = new(4, 0, 9, 0);
        return Box(Columns("*,Auto,Auto,Auto", message, counts, stats, Label("Vulkan   ·   Maxy 0.3.9   ", Mint, 11)), "242628", 0);
    }
}
