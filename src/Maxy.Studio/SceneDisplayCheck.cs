using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Maxy.Rendering;

namespace Maxy.Studio;

sealed partial class Studio
{
    async Task VerifyGeometryView(Action<string> shot, string dir)
    {
        var deadline = Stopwatch.StartNew();
        async Task Wait(Func<bool> ready)
        {
            while (!ready())
            {
                if (failed || deadline.Elapsed.TotalSeconds > 65) throw new Exception("Scene display timeout " + status.Text);
                await Task.Delay(35);
            }
        }
        await Wait(() => !compiling && !scriptsPending);
        var original = view.Lighting;
        var dual = dock.Dual;
        var log = new List<string> { "view,distance,source,submitted,visible,clusters,base,middle,fine,full,misses" };
        async Task<GeometryStats> Capture(string name, GeometryView mode, float distance)
        {
            var frame = view.RenderedFrames;
            view.Distance = distance;
            SetDisplay(mode);
            await Wait(() => view.RenderedFrames > frame && !view.GeometryPending);
            UpdateGeometryOverlay();
            await Task.Delay(100);
            var g = view.Geometry;
            if (!g.Active || g.Visible != g.BasePages + g.MiddlePages + g.FinePages + g.FullPages ||
                view.Lighting != original || g.Misses > 0 || view.TriangleCount < g.Triangles)
                throw new Exception(name + " invalid submission " + g);
            log.Add(FormattableString.Invariant($"{name},{distance},{view.TriangleCount},{g.Triangles},{g.Visible},{g.Meshlets},{g.BasePages},{g.MiddlePages},{g.FinePages},{g.FullPages},{g.Misses}"));
            shot(name);
            File.WriteAllLines(Path.Combine(dir, "geometry-view.csv"), log);
            return g;
        }
        try
        {
            dock.SetDual(false);
            Tab(false);
            await VerifyToolbarSizing(shot);
            view.Target = new(0, 1.73f, 0);
            view.Pitch = .25f;
            view.Yaw = .24f;
            view.InspectError = 12;
            view.Distance = 6.6f;
            ToggleSheet(SceneSheet.Display);
            await Task.Delay(240);
            shot("geometry-menu");
            var button = scenePopup.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Tag, GeometryView.Triangles));
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (openSheet != null || view.DisplayMode != GeometryView.Triangles) throw new Exception("Triangle menu");
            var near = await Capture("geometry-near", GeometryView.Triangles, 6.6f);
            ToggleGeometryBaseline();
            await Capture("geometry-clusters", GeometryView.Meshlets, 6.6f);
            await Capture("geometry-wire", GeometryView.Wireframe, 6.6f);
            await Capture("geometry-normals", GeometryView.Normals, 6.6f);
            await Capture("geometry-levels", GeometryView.Levels, 6.6f);
            await Capture("geometry-mid", GeometryView.Levels, 14);
            await Capture("geometry-far-levels", GeometryView.Levels, 32);
            var far = await Capture("geometry-far", GeometryView.Triangles, 32);
            if (!geometryComparison.IsVisible || geometryComparison.Text?.Contains('-') != true)
                throw new Exception("Missing live geometry comparison");
            var again = await Capture("geometry-return", GeometryView.Triangles, 6.6f);
            if (near.Visible != far.Visible || near.Triangles <= far.Triangles || again.Triangles != near.Triangles)
                throw new Exception("Expected a reversible LOD change at constant visibility");
            Tab(true);
            await Task.Delay(320);
            if (geometryOverlay.IsVisible || view.Lighting != original) throw new Exception("Debug mode affected Game");
            shot("geometry-game");
            Tab(false);
            SetDisplay(GeometryView.Shaded);
            await Task.Delay(300);
            shot("geometry-shaded");
        }
        finally { dock.SetDual(dual); }
    }
}
