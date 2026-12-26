using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;

namespace Maxy.Studio;

sealed partial class Studio
{
    // The timer dispatches Step before scheduling paint. Pair its measurements with the
    // completed paints read on the next timer tick. Never count a cached image twice.
    readonly record struct RenderSample(int Draws, double Mesh, double Driver, double? Gpu,
        int Triangles, int Width, int Height, int Probes = -1, int VoxelBytes = 0)
    {
        public static RenderSample Read(Viewport? camera, ref long prior)
        {
            if (camera == null) { prior = 0; return default; }
            var draws = Math.Max(0, camera.RenderedFrames - prior);
            prior = camera.RenderedFrames;
            if (draws == 0) return default;
            return new((int)draws, camera.MeshMilliseconds, Math.Max(0, camera.FrameMilliseconds - camera.MeshMilliseconds),
                camera.GpuMilliseconds, camera.SubmittedTriangles, camera.PixelWidth, camera.PixelHeight, camera.UpdatedProbes, camera.VoxelBytes);
        }
    }
    readonly record struct ProfileFrame(long Id, double Interval, double Simulation, int Steps,
        RenderSample SceneView, RenderSample GameView, double Heap, long Allocated, int G0, int G1, int G2)
    {
        public double Mesh => SceneView.Mesh + GameView.Mesh;
        public double Driver => SceneView.Driver + GameView.Driver;
        public double? Gpu => (SceneView.Draws > 0 && SceneView.Gpu == null || GameView.Draws > 0 && GameView.Gpu == null ||
            GameView.Draws + SceneView.Draws == 0) ? null : SceneView.Gpu.GetValueOrDefault() + GameView.Gpu.GetValueOrDefault();
        public string Csv() => FormattableString.Invariant(
            $"{Id},{Interval:R},{Simulation:R},{Steps},{SceneView.Draws},{SceneView.Mesh:R},{SceneView.Driver:R},{SceneView.Gpu:R},{SceneView.Triangles},{GameView.Draws},{GameView.Mesh:R},{GameView.Driver:R},{GameView.Gpu:R},{GameView.Triangles},{Heap:R},{Allocated},{G0},{G1},{G2},{SceneView.Probes},{SceneView.VoxelBytes},{GameView.Probes},{GameView.VoxelBytes}");
    }

    sealed class ProfileHistory
    {
        readonly ProfileFrame[] frames = new ProfileFrame[300];
        int next;
        public int Count { get; private set; }
        public bool Frozen { get; private set; }
        public int Cursor { get; private set; } = -1;
        public ProfileFrame this[int i] => (uint)i >= (uint)Count ? throw new IndexOutOfRangeException() :
            frames[(next + frames.Length - Count + i) % frames.Length];
        public void Add(ProfileFrame frame)
        {
            if (Frozen) return;
            frames[next] = frame;
            next = (next + 1) % frames.Length;
            Count = Math.Min(frames.Length, Count + 1);
            Cursor = Count - 1;
        }
        public void Select(int index)
        {
            if (Count == 0) return;
            Cursor = Math.Clamp(index, 0, Count - 1);
            Frozen = true;
        }
        public void Resume() { Cursor = Count - 1; Frozen = false; }
        public void Clear() { next = Count = 0; Resume(); }
        public string[] Csv()
        {
            var rows = new string[Count + 1];
            rows[0] = "tick,interval_ms,simulation_ms,steps,scene_draws,scene_mesh_ms,scene_driver_ms,scene_gpu_ms,scene_triangles,game_draws,game_mesh_ms,game_driver_ms,game_gpu_ms,game_triangles,heap_mib,allocated_bytes,gen0,gen1,gen2,scene_probes,scene_voxel_bytes,game_probes,game_voxel_bytes";
            for (int i = 0; i < Count; ++i) rows[i + 1] = this[i].Csv();
            return rows;
        }
    }

    readonly ProfileHistory history = new();
    Window? profiler;
    Action? refreshProfile;
    double nextProfileRefresh;
    long profileId, lastMainDraw, lastSecondDraw;
    WeakReference<Viewport>? sampledSecond;
    readonly record struct Counters(double Cpu, int Steps, bool IsGame, long Bytes, int G0, int G1, int G2);
    Counters? priorTick;
    bool lastProfilePlaying, heldAfterStop;

    void SampleProfiler(double elapsedMs, double simulationMs, int steps)
    {
        bool playing = view.Game != null;
        if (playing && !lastProfilePlaying && (!history.Frozen || heldAfterStop))
        {
            // Exclude the hub, scene editing and previous sessions from play averages.
            history.Clear();
            heldAfterStop = false;
            priorTick = null;
        }
        if (!playing && lastProfilePlaying && !history.Frozen && history.Count > 0)
        {
            // Keep the last play session available even if the window opens after Stop.
            history.Select(history.Cursor);
            heldAfterStop = true;
            refreshProfile?.Invoke();
        }
        lastProfilePlaying = playing;
        if (history.Frozen) { priorTick = null; return; }
        var now = new Counters(simulationMs, steps, view.GameTab, GC.GetTotalAllocatedBytes(false),
            GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2));
        if (second == null) sampledSecond = null;
        else if (sampledSecond == null || !sampledSecond.TryGetTarget(out var previous) || previous != second)
        {
            sampledSecond = new(second);
            lastSecondDraw = 0;
        }
        var primary = RenderSample.Read(view, ref lastMainDraw);
        var secondary = RenderSample.Read(second, ref lastSecondDraw);
        if (priorTick is { } before && elapsedMs > 0 && double.IsFinite(elapsedMs))
        {
            history.Add(new(++profileId, elapsedMs, before.Cpu, before.Steps, before.IsGame ? default : primary,
                before.IsGame ? primary : secondary, GC.GetTotalMemory(false) / 1048576d,
                Math.Max(0, now.Bytes - before.Bytes), now.G0 - before.G0, now.G1 - before.G1, now.G2 - before.G2));
        }
        priorTick = now;
        if (refreshProfile != null && clock.Elapsed.TotalSeconds >= nextProfileRefresh)
        {
            nextProfileRefresh = clock.Elapsed.TotalSeconds + .125;
            refreshProfile();
        }
    }

    void ShowProfiler()
    {
        if (profiler != null)
        {
            if (profiler.WindowState == WindowState.Minimized) profiler.WindowState = WindowState.Normal;
            profiler.Activate();
            return;
        }
        var window = profiler = new Window
        {
            Title = "性能分析器  ·  Maxy Profiler", Icon = Icon, Width = 1040, Height = 596,
            MinWidth = 906, MinHeight = 560, FontFamily = FontFamily, Background = Ink("242528"),
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var body = new Grid { RowDefinitions = new("40,*,54") };
        var tools = Row(5);
        var state = Label("", "92C3F7", 12, true);
        var summary = Label("", White, 12);
        var cursor = Label("", "F4D59E", 12, true);
        var detail = new StackPanel();
        var graph = new ProfilePlot(history, i => { history.Select(i); refreshProfile?.Invoke(); });
        var freeze = Btn("冻结", ToggleRecording);
        void ToggleRecording()
        {
            heldAfterStop = false;
            if (history.Frozen) history.Resume(); else history.Select(history.Cursor);
            refreshProfile?.Invoke();
        }
        void Select(int i) { history.Select(i); refreshProfile?.Invoke(); }
        var prev = Command("M15 3 L7 10 L15 17", "", "前一个采样   ←", () => Select(history.Cursor - 1));
        var next = Command("M5 3 L13 10 L5 17", "", "后一个采样   →", () => Select(history.Cursor + 1));
        var tip = Label("拖动曲线冻结采样，按 ← / → 逐项查看，空格继续或冻结。游戏运行不受影响。", "BCD1E5", 12);
        var export = Btn("导出 CSV", Export);
        tools.Children.Add(freeze);
        tools.Children.Add(prev);
        tools.Children.Add(next);
        var clear = Btn("清空", () => { history.Clear(); heldAfterStop = false; priorTick = null; refreshProfile?.Invoke(); });
        Help(clear, "清空采样", "移除当前历史记录。需要保留数据时请先导出 CSV。");
        Help(state, "采样状态", "最多保留最近 300 次更新。停止试玩后保留历史，方便回看。");
        Help(summary, "采样统计", "FPS 按各视图重绘次数计算。更新 P95 表示至少 95% 的采样间隔不超过这个值。");
        Help(cursor, "当前采样", "井号后是采样编号，右侧是它在历史记录中的位置。按 Home 或 End 跳到最早或最新的采样。");
        Help(freeze, "冻结或继续采样", "按空格切换。冻结后可以拖动曲线逐项查看，游戏仍会运行。");
        Help(export, "导出 CSV", "保存点击时保留的全部采样，包括未选中的记录。");
        tools.Children.Add(clear);
        tools.Children.Add(export);
        tools.Children.Add(Divider());
        tools.Children.Add(state);
        var top = Columns("Auto,*,Auto", tools, new Border(), summary);
        Put(body, Box(top, "37383B", 8), 0);
        var sidebar = new StackPanel { Spacing = 6, Children = { cursor, detail } };
        var middle = Columns("*,304", graph, Box(new ScrollViewer { Content = sidebar }, "303135", 12));
        middle.Margin = new(8);
        Put(body, middle, 0, 1);
        var scope = Label("编辑器每次更新采样，双视图耗时按各自最近一次绘制合计。提交含等待与回读，GPU 时间与它重叠。内存与 GC 为整个进程。", Gray, 11);
        Put(body, Box(new StackPanel { Spacing = 3, Children = { tip, scope } }, "303135", 8), 0, 2);
        window.Content = body;
        async void Export()
        {
            var rows = history.Csv();
            try
            {
                var file = await window.StorageProvider.SaveFilePickerAsync(new()
                {
                    Title = "保存性能采样", DefaultExtension = "csv", SuggestedFileName = "Maxy-Profile.csv",
                    FileTypeChoices = [new FilePickerFileType("CSV") { Patterns = ["*.csv"] }]
                });
                if (file == null) return;
                await using var target = await file.OpenWriteAsync();
                if (target.CanSeek) target.SetLength(0);
                await using var writer = new StreamWriter(target);
                foreach (var row in rows) await writer.WriteLineAsync(row);
                await writer.FlushAsync();
                tip.Text = $"已导出 {rows.Length - 1} 个采样到 {file.Name}";
            }
            catch (Exception ex) { tip.Text = "导出失败  " + ex.Message; }
        }

        var values = new List<TextBlock>();
        void Field(string key, string explanation, string color = White)
        {
            var value = Label("—", color, 12);
            values.Add(value);
            var name = Label(key, Gray, 12);
            Help(name, key, explanation);
            var pair = Columns("*,Auto", name, value);
            pair.Height = 21;
            detail.Children.Add(pair);
        }
        void Section(string title)
        {
            var section = Label(title, "E1E5EA", 12, true);
            section.Margin = new(0, 7, 0, 3);
            detail.Children.Add(section);
        }
        Section("时间分解");
        Field("更新间隔", "相邻两次编辑器更新之间的时间，包含等待时间。间隔突然变长时可检查同一采样的模拟和绘制耗时。", ProfilePlot.Interval);
        Field("模拟 / 步数", "本次更新执行模拟的 CPU 耗时和固定时间步数。更新较慢时可能需要连续执行多步。", ProfilePlot.Simulation);
        Field("构建网格", "CPU 为场景和游戏视图准备绘制网格的耗时。未重绘时显示横线。", ProfilePlot.Mesh);
        Field("提交与回读", "提交绘制命令、等待 GPU 和读回图像的耗时。与 GPU 绘制时间有重叠，请勿相加。", ProfilePlot.Driver);
        Field("GPU 绘制", "GPU 执行绘制的耗时。设备不支持计时时仍可查看提交与回读。", ProfilePlot.Gpu);
        foreach (string title in new[] { "场景视图", "游戏视图" })
        {
            Section(title);
            Field("分辨率 / 绘制", "该视图渲染图像的像素宽高，以及此次更新期间的重绘次数。");
            Field("三角形 / 顶点", "该视图最近一次绘制的三角形数量。顶点数按每个三角形三个顶点计算，包含重复顶点。");
            Field("GI 探针 / 上传", "最近一次绘制更新的探针数和体素上传量。零表示沿用缓存，两级完整更新为 32,768 个探针。上传量不含距离场、探针索引和网格。");
            Field("提交 / GPU   ms", "该视图最近一次绘制的提交与回读耗时、GPU 绘制耗时。两项可能重叠。");
        }
        Section("托管内存");
        Field("堆大小", "整个编辑器进程的托管内存估计值，不包含显存和原生分配。");
        Field("分配估计", "整个进程自上次更新以来分配的托管内存，期间已被回收的分配也计入。", ProfilePlot.Allocation);
        Field("GC   0 / 1 / 2", "自上次更新以来各代垃圾回收的次数。回收高代时也会回收低代，因此三项不能直接相加。");
        void Refresh()
        {
            graph.InvalidateVisual();
            bool empty = history.Count == 0;
            state.Text = $"{(heldAfterStop ? "停止保留" : history.Frozen ? "已冻结" : "采集中")}    {history.Count} / 300";
            freeze.Content = history.Frozen ? "继续" : "冻结";
            freeze.Background = Ink(history.Frozen ? "416181" : "515257");
            prev.IsEnabled = history.Cursor > 0;
            next.IsEnabled = history.Cursor < history.Count - 1;
            export.IsEnabled = freeze.IsEnabled = !empty;
            if (empty)
            {
                summary.Text = cursor.Text = "";
                foreach (var value in values) value.Text = "—";
                return;
            }
            var selected = history[history.Cursor];
            double total = 0;
            int sceneDraws = 0, gameDraws = 0;
            Span<double> intervals = stackalloc double[history.Count];
            for (int i = 0; i < history.Count; i++)
            {
                var frame = history[i];
                total += intervals[i] = frame.Interval;
                sceneDraws += frame.SceneView.Draws;
                gameDraws += frame.GameView.Draws;
            }
            intervals.Sort();
            double p95 = intervals[(int)Math.Ceiling(.95 * history.Count) - 1];
            summary.Text = $"近 {total / 1000:F1} s    场景 {sceneDraws * 1000 / total:F1} FPS    游戏 {gameDraws * 1000 / total:F1} FPS    更新 P95  {p95:F2} ms";
            cursor.Text = $"采样  #{selected.Id}    ·    {history.Cursor + 1} / {history.Count}";
            int index = 0;
            void Set(string value) => values[index++].Text = value;
            Set($"{selected.Interval:F2} ms");
            Set($"{selected.Simulation:F2} ms  /  {selected.Steps}");
            bool drawn = selected.SceneView.Draws + selected.GameView.Draws > 0;
            Set(drawn ? $"{selected.Mesh:F2} ms" : "—");
            Set(drawn ? $"{selected.Driver:F2} ms" : "—");
            Set(selected.Gpu is double gpu ? $"{gpu:F2} ms" : drawn ? "不支持计时" : "—");
            void Camera(RenderSample r)
            {
                Set(r.Draws == 0 ? "未重绘" : $"{r.Width} × {r.Height}  /  {r.Draws}");
                Set(r.Draws == 0 ? "—" : $"{r.Triangles:N0} / {r.Triangles * 3:N0}");
                Set(r.Draws == 0 ? "—" : r.Probes < 0 ? "关闭" : $"{r.Probes:N0} / {r.VoxelBytes / 1024.0:0.#} KiB");
                Set(r.Draws == 0 ? "—" : $"{r.Driver:F2} / {(r.Gpu?.ToString("F2") ?? "—")}");
            }
            Camera(selected.SceneView);
            Camera(selected.GameView);
            Set($"{selected.Heap:F2} MiB");
            Set($"{selected.Allocated / 1024d:N1} KiB");
            Set($"{selected.G0} / {selected.G1} / {selected.G2}");
        }
        window.KeyDown += (_, e) =>
        {
            switch (e.Key)
            {
                case Key.Left: Select(history.Cursor - 1); break;
                case Key.Right: Select(history.Cursor + 1); break;
                case Key.Space: ToggleRecording(); break;
                case Key.End: Select(history.Count - 1); break;
                case Key.Home: Select(0); break;
                case Key.Escape: window.Close(); break;
                default: return;
            }
            e.Handled = true;
        };
        window.Closed += (_, _) => { refreshProfile = null; profiler = null; if (!heldAfterStop) history.Resume(); };
        refreshProfile = Refresh;
        Refresh();
        window.Show(this);
    }
}
