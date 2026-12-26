using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Maxy.Presentation;
using UI = Maxy.Runtime.GameUI;

AppBuilder.Configure<Application>().UseHeadless(new AvaloniaHeadlessPlatformOptions()).SetupWithoutStarting();
Application.Current!.Styles.Add(new FluentTheme());
var canvas = new GameCanvas();
var window = new Window { Width = 400, Height = 300, Content = canvas };
var reads = 0;
var activated = -1;
var items = new UI.VirtualList(1_000_000, i => { reads++; return $"地点 {i}"; }, i => activated = i, 28)
    { Width = 180, Height = 140, Id = "places" };
canvas.Bind(new UI.Root(new UI.Panel(UI.Anchor.Center, items)));
window.Show();
var viewer = (ScrollViewer)canvas.ControlFor("places")!;
var rows = (Canvas)viewer.Content!;
void Render()
{
    for (int i = 0; i < 3; i++)
    {
        canvas.Refresh();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }
}
void Check(bool ok, string name)
{
    if (!ok) throw new Exception($"{name}: {rows.Children.Count} rows, {reads} reads, {viewer.Viewport}, {viewer.Offset}");
    Console.WriteLine($"PASS {name}: {rows.Children.Count} controls, {reads} reads");
}
try
{
    Render();
    Check(rows.Children.Count is > 0 and <= 8 && reads < 16, "initial page");
    viewer.Offset = new(0, 28 * 500_000);
    Render();
    Check(rows.Children.Count <= 8 && reads < 24, "jump to item 500000");
    var row = rows.Children.OfType<Button>().Single(b => b.Tag is 500_000);
    row.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    Check(activated == 500_000 && items.SelectedIndex == activated, "activate recycled button");
    var baseline = reads;
    Render();
    Check(reads == baseline, "idle frames do no work");
    viewer.Offset += new Vector(0, 28);
    Render();
    Check(reads == baseline + 1, "one-row scroll reads one more item");
    items.Count = 1;
    Render();
    Check(rows.Children.Count == 1 && viewer.Offset.Y == 0 && items.SelectedIndex == -1, "data shrink");
    items.Count = 0;
    Render();
    Check(rows.Children.Count == 0, "empty data");
}
finally { window.Close(); }
