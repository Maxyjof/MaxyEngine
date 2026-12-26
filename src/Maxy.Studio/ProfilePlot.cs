using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Maxy.Studio;

sealed partial class Studio
{
    sealed class ProfilePlot : Control
    {
        public const string Interval = "C9D0D9", Simulation = "79D5B3", Mesh = "D1A1F1",
            Driver = "72B8FF", Gpu = "FFBD73", Allocation = "7AD4DF";
        readonly ProfileHistory data;
        readonly Action<int> select;
        int paintedCount;
        long paintedStart;
        readonly record struct Trace(string Name, Pen Pen, Func<ProfileFrame, double?> Read);
        static readonly Trace[] update = [new("更新间隔", new(Ink(Interval), 1.4), f => f.Interval)];
        static readonly Trace[] costs =
        [
            new("模拟", new(Ink(Simulation), 1.6), f => f.Simulation),
            new("构建网格", new(Ink(Mesh), 1.6), f => f.Mesh),
            new("提交与回读", new(Ink(Driver), 1.6), f => f.Driver),
            new("GPU", new(Ink(Gpu), 1.6), f => f.Gpu)
        ];
        static readonly Trace[] memory = [new("托管分配估计", new(Ink(Allocation), 1.6), f => f.Allocated / 1024d)];
        const double left = 64;
        double WidthOfPlot => Math.Max(1, Bounds.Width - left - 18);
        public ProfilePlot(ProfileHistory history, Action<int> selected)
        {
            data = history;
            select = selected;
            Cursor = new Cursor(StandardCursorType.Cross);
            void Scrub(PointerEventArgs e)
            {
                double position = Math.Clamp((e.GetPosition(this).X - left) / WidthOfPlot, 0, 1);
                if (paintedCount == 0 || data.Count == 0) return;
                // The live plot is throttled. Resolve the visible tick even if the ring advanced.
                var id = paintedStart + (int)Math.Round(position * (paintedCount - 1));
                select((int)(id - data[0].Id));
                e.Handled = true;
            }
            PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
                e.Pointer.Capture(this);
                Scrub(e);
            };
            PointerMoved += (_, e) => { if (e.Pointer.Captured == this) Scrub(e); };
            PointerReleased += (_, e) => { if (e.Pointer.Captured == this) e.Pointer.Capture(null); };
        }

        public override void Render(DrawingContext c)
        {
            paintedCount = data.Count;
            paintedStart = paintedCount == 0 ? 0 : data[0].Id;
            double width = WidthOfPlot, band = Bounds.Height / 3;
            c.DrawRectangle(Ink("252629"), null, new Rect(Bounds.Size));
            if (band < 50) return;
            var grid = new Pen(Ink("393D42"));
            var mark = new Pen(Ink("F7D49D"));
            var muted = Ink("9EA6B1");
            var face = new Typeface("Microsoft YaHei UI, Segoe UI");
            void Text(string text, double x, double y, IBrush? color = null) =>
                c.DrawText(new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                    face, 11, color ?? muted), new Point(x, y));
            double X(int i) => left + width * i / Math.Max(1, data.Count - 1);
            void Chart(int row, Trace[] traces, string units, double minimum)
            {
                double y = row * band;
                double top = y + 29, bottom = y + band - 16;
                Text(units, 10, y + 6);
                double legend = left;
                double max = minimum;
                foreach (var t in traces)
                {
                    c.DrawLine(t.Pen, new(legend, y + 14), new(legend + 14, y + 14));
                    Text(t.Name, legend + 20, y + 6, t.Pen.Brush);
                    legend += 102;
                    for (int i = 0; i < data.Count; i++)
                        if (t.Read(data[i]) is double value) max = Math.Max(value, max);
                }
                var span = Math.Pow(10, Math.Floor(Math.Log10(max)));
                double high = Math.Ceiling(max / span * 2) * span / 2;
                double Y(double value) => bottom - (bottom - top) * value / high;
                c.DrawRectangle(Ink("1C1D20"), null, new(left, top, width, bottom - top));
                for (int i = 0; i < 9; i++)
                {
                    double x = left + i * width / 8;
                    c.DrawLine(grid, new(x, top), new(x, bottom));
                }
                for (int i = 0; i <= 2; i++)
                {
                    double v = i * high / 2;
                    Text(v.ToString("0.##"), 10, Y(v) - 7);
                    c.DrawLine(grid, new(left, Y(v)), new(left + width, Y(v)));
                }
                if (data.Count == 0) return;
                if (row == 0)
                {
                    double targetY = Y(1000d / 60);
                    c.DrawLine(new Pen(Ink("66744D"), 1), new(left, targetY), new(left + width, targetY));
                    Text("60 Hz  ·  16.67 ms", left + width - 113, y + 6, Ink("AFBF91"));
                }
                foreach (var t in traces)
                {
                    var path = new StreamGeometry();
                    using (var ctx = path.Open())
                    {
                        bool started = false;
                        for (int i = 0; i < data.Count; i++)
                        {
                            if (t.Read(data[i]) is double value)
                            {
                                var p = new Point(X(i), Y(value));
                                if (!started) ctx.BeginFigure(p, false);
                                else ctx.LineTo(p);
                                started = true;
                            }
                            else if (started) { ctx.EndFigure(false); started = false; }
                        }
                        if (started) ctx.EndFigure(false);
                    }
                    c.DrawGeometry(null, t.Pen, path);
                }
                double sx = X(data.Cursor);
                c.DrawLine(mark, new(sx, top), new(sx, bottom));
                foreach (var t in traces)
                    if (t.Read(data[data.Cursor]) is double selected)
                        c.DrawEllipse(t.Pen.Brush, null, new(sx, Y(selected)), 3, 3);
            }
            Chart(0, update, "ms", 20);
            Chart(1, costs, "ms", 1);
            Chart(2, memory, "KiB", 16);
        }
    }

    async Task VerifyProfiler(Action<string> screenshot)
    {
        var test = new ProfileHistory();
        for (int i = 0; i < 333; i++) test.Add(default(ProfileFrame) with { Id = i });
        test.Select(17);
        test.Add(default);
        if (test.Count != 300 || test[0].Id != 33 || test[test.Cursor].Id != 50 || test.Csv().Length != 301)
            throw new Exception("Profiler history indexing / frozen / CSV failed");
        test.Clear();
        if (test.Count != 0 || test.Frozen) throw new Exception("Profile clear failed");

        ShowProfiler();
        try
        {
            await Task.Delay(380);
            var window = profiler!;
            int chosen = history.Count - 1;
            while (chosen >= 0 && (history[chosen].SceneView.Draws == 0 || history[chosen].GameView.Draws == 0 ||
                   history[chosen].Steps == 0)) chosen--;
            if (chosen < 0) throw new Exception("Missing rendered dual-view profiler sample");
            history.Select(chosen);
            refreshProfile?.Invoke();
            window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Left });
            if (!history.Frozen || history.Cursor != Math.Max(0, chosen - 1)) throw new Exception("Profile left key failed");
            if (chosen > 0) window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Right });
            if (history.Cursor != chosen) throw new Exception("Profile right key failed");
            await Task.Delay(130);
            using var shot = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height));
            CheckAlignment(window, "profiler");
            shot.Render(window);
            shot.Save(Path.Combine(Program.Root, "Verification", project.ModuleName, "profiler.png"), new PngBitmapEncoderOptions());
            screenshot("profile-game");
        }
        finally { profiler?.Close(); }
    }
}
