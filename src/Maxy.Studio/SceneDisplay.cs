using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Maxy.Rendering;

namespace Maxy.Studio;

sealed partial class Viewport
{
    internal GeometryView DisplayMode;
    internal bool InspectVirtual = true, InspectStats = true, InspectGrid;
    internal float? InspectError;
    bool displayDirty;
    internal void RefreshDisplay()
    {
        displayDirty = true;
        InvalidateVisual();
    }
}

sealed partial class Studio
{
    const string DisplayGlyph = "M10 1L19 17H1Z M10 1L10 11L1 17 M10 11L19 17";
    static readonly (GeometryView Mode, string Name, string Icon, string Key, string Hint)[] SceneModes =
    [
        (GeometryView.Shaded, "正常着色", Cube, "项目画质", "恢复场景原有材质、光照和几何设置。"),
        (GeometryView.Triangles, "三角形", DisplayGlyph, "每面异色", "为本帧提交的每个三角形着色。滚轮缩放，观察轮廓和三角形密度变化。"),
        (GeometryView.Meshlets, "网格簇", "M10 1L19 6V15L10 19L1 15V6Z M1 6L10 11L19 6 M10 11V19", "Meshlets", "每种颜色标识一个网格簇，最多 128 个源三角形。灰色表示没有可用的分簇数据。"),
        (GeometryView.Levels, "细节层级", "M1 6L10 1L19 6L10 11Z M1 10L10 15L19 10 M1 14L10 19L19 14", "实际 LOD", "按 GPU 实际使用的层级着色。蓝、青、黄、红由粗到细，红色也包括无法简化的网格簇。"),
        (GeometryView.Wireframe, "线框", "M2 2H18V18H2Z M2 2L18 18 M2 18L18 2", "可见边", "显示可见表面的三角形边，不显示被遮挡的背面。"),
        (GeometryView.Normals, "世界法线", AxesIcon, "XYZ → RGB", "将世界空间法线分量映射到颜色。没有顶点法线的表面使用面法线。")
    ];

    void SetDisplay(GeometryView mode)
    {
        if (mode == GeometryView.Shaded) geometryBaseline = null;
        view.DisplayMode = mode;
        if (mode is GeometryView.Levels or GeometryView.Meshlets) view.InspectVirtual = true;
        view.RefreshDisplay();
        SyncSceneToggles();
        UpdateGeometryOverlay();
    }

    readonly TextBlock geometryComparison = Label("", Mint, 11);
    readonly Button pinGeometry = Btn("记录对比", () => { });
    (int Faces, int Visible, int Source, int Width, int Height)? geometryBaseline;

    void ToggleGeometryBaseline()
    {
        geometryBaseline = geometryBaseline == null
            ? (view.SubmittedTriangles, view.Geometry.Visible, view.TriangleCount, view.PixelWidth, view.PixelHeight)
            : null;
        lastGeometryFrame = -1;
        UpdateGeometryOverlay();
    }

    readonly TextBlock geometryTitle = Label("", White, 12, true);
    readonly TextBlock geometryTotals = Label("", White, 12);
    readonly TextBlock geometryDetails = Label("", "BFC9D5", 11);
    readonly StackPanel geometryLevels = Row(9);
    readonly TextBlock[] levelCounts = [Label("", "83ACFF", 11), Label("", "48E4C0", 11),
        Label("", "FFCA5E", 11), Label("", "FF8982", 11)];
    Border geometryOverlay = null!;
    long lastGeometryFrame = -1;

    void BuildGeometryOverlay(Grid screen)
    {
        var body = new StackPanel { Spacing = 5 };
        var backToShaded = Command("M3 3L17 17 M17 3L3 17", "", "退出诊断，返回正常着色", () => SetDisplay(GeometryView.Shaded));
        backToShaded.Background = Brushes.Transparent;
        backToShaded.Width = 21;
        backToShaded.Padding = default;
        pinGeometry.Click += (_, _) => ToggleGeometryBaseline();
        pinGeometry.Height = 20;
        pinGeometry.FontSize = 11;
        pinGeometry.Padding = new(6,0);
        Help(pinGeometry, "记录对比", "固定本帧提交量，再移动相机。可见簇数量变化时，差值也包含视锥剔除。再次点击清除记录。");
        body.Children.Add(Columns("*,Auto", geometryTitle, backToShaded));
        body.Children.Add(Columns("*,Auto", geometryTotals, pinGeometry));
        geometryTotals.Margin = new(0, 0, 9, 0);
        body.Children.Add(geometryComparison);
        body.Children.Add(geometryLevels);
        body.Children.Add(geometryDetails);
        geometryOverlay = Box(body, "E01A1E26", 10, 5);
        geometryOverlay.HorizontalAlignment = HorizontalAlignment.Right;
        geometryOverlay.VerticalAlignment = VerticalAlignment.Bottom;
        geometryOverlay.Margin = new(10);
        geometryOverlay.IsVisible = false;
        screen.Children.Add(geometryOverlay);
        string[] colors = ["447DFA", "20D9B4", "FFBE38", "FF5C59"];
        for (int i = 0; i < colors.Length; i++)
        {
            var group = Row(4);
            group.Children.Add(new Border { Background = Ink(colors[i]), Width = 8, Height = 8, CornerRadius = new(2) });
            group.Children.Add(levelCounts[i]);
            geometryLevels.Children.Add(group);
        }
        Help(geometryTotals, "主视图提交三角形", "分子是本帧 GPU 绘制指令提交的三角形数，分母是场景源面数。视锥剔除和简化都会影响该比例。");
        Help(geometryLevels, "各层级网格簇数", "按照当前实际绘制的粗层、中层、精细层和原始层统计。原始层也包含不可简化的簇。");
        Help(geometryDetails, "几何流送", "每簇均值能辅助区分减面和视锥剔除。缺页表示当前层级还达不到请求的精度。");
    }

    void UpdateGeometryOverlay()
    {
        if (geometryOverlay == null) return;
        bool show = !view.GameTab && view.DisplayMode != GeometryView.Shaded && view.InspectStats;
        if (show && geometryOverlay.IsVisible && view.RenderedFrames == lastGeometryFrame) return;
        geometryOverlay.IsVisible = show;
        if (!show) return;
        lastGeometryFrame = view.RenderedFrames;
        var g = view.Geometry;
        var name = SceneModes.First(s => s.Mode == view.DisplayMode).Name;
        var error = view.InspectError ?? view.Lighting.GeometryError;
        geometryTitle.Text = g.Active ? $"{name}   ·   {error:0.##} px   ·   {g.Visible:N0} / {g.Meshlets:N0} 簇" : name;
        geometryTotals.Text = $"提交  {view.SubmittedTriangles:N0}   /   {view.TriangleCount:N0}  三角形";
        pinGeometry.Content = geometryBaseline == null ? "记录对比" : "清除对比";
        pinGeometry.IsEnabled = geometryBaseline != null || g.Active && !view.GeometryPending && g.Triangles > 0;
        geometryComparison.IsVisible = geometryBaseline != null;
        if (geometryBaseline is { } mark)
        {
            double change = (double)view.SubmittedTriangles / mark.Faces - 1;
            var note = !g.Active || mark.Source != view.TriangleCount ? "几何已变" :
                mark.Width != view.PixelWidth || mark.Height != view.PixelHeight ? "分辨率已变" :
                g.Visible == mark.Visible ? "簇数相同" : $"可见簇 {g.Visible - mark.Visible:+#;-#;0}";
            geometryComparison.Text = $"基准 {mark.Faces:N0}    {change:+0.0%;-0.0%;0%}    ·    {note}";
        }
        geometryLevels.IsVisible = g.Active;
        if (g.Active)
        {
            levelCounts[0].Text = $"粗 {g.BasePages}";
            levelCounts[1].Text = $"中 {g.MiddlePages}";
            levelCounts[2].Text = $"细 {g.FinePages}";
            levelCounts[3].Text = $"原 {g.FullPages}";
            var avg = g.Visible == 0 ? 0 : g.Triangles / (double)g.Visible;
            geometryDetails.Text = $"均值 {avg:0.0} 面/簇    驻留 {g.ResidentPages}    缺页 {g.Misses}";
        }
        else geometryDetails.Text = !view.InspectVirtual ? "原始网格   ·   未使用虚拟几何" :
            g.Building ? "正在构建网格簇，暂时显示原始几何" :
            view.TriangleCount == 0 ? "当前场景没有网格" : "虚拟几何不可用，回退到原始网格";
    }
}
