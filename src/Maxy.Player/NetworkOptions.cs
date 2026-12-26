using Avalonia;
using Avalonia.Controls;

namespace Maxy.Player;

sealed record NetworkOptions(string Host, int Port, string Room, int Latency, int Loss,
    int Index, int Count, int Expected, int ParentPid, string? Ready, string? Verification)
{
    public static NetworkOptions? Parse(string[] args)
    {
        string? Read(string key)
        {
            int index = Array.IndexOf(args, key);
            if (index < 0) return null;
            if (index + 1 == args.Length || string.IsNullOrWhiteSpace(args[index + 1]) ||
                args[index + 1].StartsWith("--", StringComparison.Ordinal))
                throw new ArgumentException($"缺少 {key} 参数值。");
            return args[index + 1];
        }
        int Number(string key, int min, int max, int fallback)
        {
            if (Read(key) is not { } raw) return fallback;
            if (!int.TryParse(raw, out int value) || value < min || value > max)
                throw new ArgumentException($"{key} 范围为 {min}–{max}。");
            return value;
        }
        if (Read("--join") is not { } host) return null;
        string room = Read("--room") ?? "Maxy";
        if (room.Length is < 1 or > 24 || room.Any(c => !char.IsLetterOrDigit(c) && c != '_' && c != '-'))
            throw new ArgumentException("房间名限 1–24 个字母、数字、下划线或短横线。");
        int index = Number("--player-index", 1, 16, 1);
        int count = Number("--players", 1, 16, Math.Max(index, 2));
        if (count < index) throw new ArgumentException("--player-index 不能大于 --players。");
        return new(host, Number("--port", 1, 65535, 9050), room,
            Number("--latency", 0, 500, 0), Number("--loss", 0, 30, 0),
            index, count, Number("--expect-players", 1, 16, 1),
            Number("--parent-pid", 1, int.MaxValue, 0), Read("--ready"), Read("--verify-dir"));
    }

    public void Arrange(Window window)
    {
        if (window.Screens.Primary is not { } screen) return;
        var area = screen.WorkingArea;
        int columns = (int)Math.Ceiling(Math.Sqrt(Count));
        int rows = (Count + columns - 1) / columns;
        int col = (Index - 1) % columns, row = (Index - 1) / columns;
        double scale = screen.Scaling;
        int width = area.Width / columns, height = area.Height / rows;
        double clientWidth = Math.Clamp(width / scale - 20, 200, 1100);
        double clientHeight = Math.Clamp(height / scale - 50, 150, Math.Max(150, clientWidth * .78));
        window.MinWidth = Math.Min(clientWidth, 440);
        window.MinHeight = Math.Min(clientHeight, 300);
        window.Width = clientWidth;
        window.Height = clientHeight;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Position = new PixelPoint(area.X + col * width + (int)((width - scale * clientWidth) / 2),
            area.Y + row * height + (int)((height - scale * (clientHeight + 36)) / 2));
    }
}
