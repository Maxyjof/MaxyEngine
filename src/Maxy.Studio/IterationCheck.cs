using Maxy.Runtime;
using System.Diagnostics;
using Avalonia;
using Avalonia.Media.Imaging;

namespace Maxy.Studio;

sealed partial class Studio
{
    void VerifyMarkerTargets()
    {
        var canvas = new Maxy.Presentation.GameCanvas();
        var marker = new Node("标记", "Visitor");
        var parent = new Node("父级", "Cube");
        var child = marker with { Parent = parent.Id };
        var projection = GameCamera.DefaultProjection(1);
        canvas.Bind(new GameUI.Root(new GameUI.Panel(GameUI.Anchor.Center, new GameUI.Label("测试"))
            { Id = "marker", WorldTarget = marker.Id }));
        void Expect(bool visible, params Node[] nodes)
        {
            canvas.ProjectMarkers(project.Module, new Document(nodes), null, projection);
            if (canvas.ControlFor("marker")?.IsVisible != visible) throw new Exception("Unexpected marker visibility");
        }
        Expect(true, marker);
        Expect(true, marker with { Name = "改名" });
        Expect(false, marker with { Inactive = true });
        Expect(false, child, parent with { Inactive = true });
        Expect(false, new Node("标记", "Visitor"));
        Expect(false);
        Expect(true, child, parent);
    }

    async Task VerifyProjectUI(Action<string> shot)
    {
        var timeout = Stopwatch.StartNew();
        async Task Wait(Func<bool> ready)
        {
            while (!ready())
            {
                if (failed || timeout.Elapsed.TotalSeconds > 45) throw new Exception(status.Text);
                await Task.Delay(40);
            }
        }
        await Wait(() => !compiling && !scriptsPending);
        await extensionTask;
        bool dual = dock.Dual;
        try
        {
            dock.SetDual(false);
            if (Designing)
            {
                await Task.Delay(300);
                if (Program.Args.Contains("--verify-world-ui"))
                {
                    await designer!.VerifyPlacement();
                    VerifyMarkerTargets();
                }
                if (Program.Args.Contains("--verify-assets")) await designer!.VerifyAssets(shot);
                else if (Program.Args.Contains("--verify-templates"))
                {
                    shot("templates-layout");
                    await designer!.VerifyTemplateView(shot);
                }
                else shot(Program.Args.Contains("--verify-world-ui") ? "world-workspace" : "counter-workspace");
            }
            Toggle();
            await Wait(() => view.Game != null && view.Time > .2);
            bool custom = Playback.VisualState(view.Scene, view.Game).Game is IGameUI || UiDocument.LoadProject(project.Root)?.Panels.Length > 0;
            if (mainUI.IsVisible != custom || overlay.IsVisible || help.IsVisible)
                throw new Exception("Unexpected default game overlays");
            shot("project-ui");
            if (Program.Args.Contains("--verify-world-ui"))
            {
                Rect Marker() => mainUI.ElementBounds("visitor") ?? throw new Exception("Missing visitor marker");
                var start = Marker();
                var hud = mainUI.ElementBounds("hud") ?? throw new Exception("Missing screen HUD");
                for (int i = 0; i < 40; i++) Simulate(view.Game!, System.Numerics.Vector2.UnitX);
                await Task.Delay(330);
                var moved = Marker();
                if (moved.X <= start.X + 10 || mainUI.ElementBounds("hud") != hud)
                    throw new Exception($"Marker or HUD drift: {start} -> {moved}");
                shot("world-moved");
                for (int i = 0; i < 400; i++) Simulate(view.Game!, System.Numerics.Vector2.UnitX);
                await Task.Delay(260);
                if (mainUI.ControlFor("visitor")!.IsVisible) throw new Exception("Offscreen marker retained");
                for (int i = 0; i < 440; i++) Simulate(view.Game!, -System.Numerics.Vector2.UnitX);
                await Task.Delay(300);
                if (Math.Abs(Marker().X - start.X) > 1) throw new Exception("Marker failed to return");
            }
            if (Program.Args.Contains("--verify-templates"))
            {
                Avalonia.Controls.Button Button(string id) => (Avalonia.Controls.Button)mainUI.ControlFor(id)!;
                double Value(string id) => ((Avalonia.Controls.ProgressBar)mainUI.ControlFor(id + "/hp")!).Value;
                static void Click(Avalonia.Controls.Button b) => b.RaiseEvent(
                    new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
                var retained = Button("coast/heal");
                var stale = Button("valley/heal");
                Click(retained);
                if (Value("coast") != 45 || Value("valley") != 60 || Value("visitor") != 78)
                    throw new Exception("Template values leaked");
                Click(Button("visitor/heal"));
                if (Value("visitor") != 88) throw new Exception("Static instance event");
                Click(Button("toggle"));
                await Wait(() => mainUI.ControlFor("valley/heal") == null);
                await Task.Delay(160);
                shot("templates-removed");
                Click(Button("toggle"));
                await Wait(() => mainUI.ControlFor("valley/heal") != null);
                Click(stale);
                if (!ReferenceEquals(retained, Button("coast/heal")) || ReferenceEquals(stale, Button("valley/heal"))
                    || Value("valley") != 60 || Value("coast") != 45)
                    throw new Exception("Template lost retained view or accepted stale callback");
                Click(Button("valley/heal"));
                if (Value("valley") != 70) throw new Exception("Recreated view lost callback");
                await Task.Delay(200);
                shot("templates-restored");
            }
            if (Program.Args.Contains("--verify-assets"))
            {
                var panel = mainUI.ControlFor("guide")!;
                var routes = (Avalonia.Controls.ScrollViewer)mainUI.ControlFor("routes")!;
                await Wait(() => panel.Opacity >= .99);
                if (routes.Extent.Height <= routes.Viewport.Height || panel.Opacity < .99) throw new Exception("Scroll or fade in");
                routes.Offset = new Vector(0, 60);
                await Task.Delay(200);
                if (routes.Offset.Y < 10) throw new Exception("Scroll failed");
                shot("assets-scrolled");
                var toggle = (Avalonia.Controls.Button)mainUI.ControlFor("openGuide")!;
                void Click() => toggle.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
                Click();
                if (panel.IsHitTestVisible) throw new Exception("Fade out still interactive");
                await Wait(() => !panel.IsVisible);
                Click();
                await Wait(() => panel.IsVisible && panel.Opacity >= .999);
                if (!panel.IsHitTestVisible) throw new Exception("Restored panel lost input");
                var image = view.GameImageBounds(view.GameRenderSize);
                Point ButtonCenter(string id)
                {
                    var uv = view.Desk.ProjectCenter(id, GameCamera.Projection(project.Module, view.Scene, view.Game, view.PreviewAspect));
                    return new Point(image.X + image.Width * uv.X, image.Y + image.Height * uv.Y);
                }
                if (view.PressSurface(image.TopLeft) || !view.PressSurface(ButtonCenter("signGuide")))
                    throw new Exception("Sign hit target");
                await Wait(() => !panel.IsVisible);
                await Task.Delay(160);
                shot("assets-console");
                var controls = ((IUiSurfaceGroup)Playback.VisualState(view.Scene, view.Game).Game!).Surfaces[1].SurfaceUI;
                var speed = controls.Find<GameUI.Slider>("walkSpeed")!;
                var track = ButtonCenter("walkSpeed");
                if (!view.PressSurface(track) || !view.Desk.Dragging) throw new Exception("Missing slider capture");
                var camera = GameCamera.Projection(project.Module, view.Scene, view.Game, view.PreviewAspect);
                var y = (float)((track.Y - image.Y) / image.Height);
                view.Desk.MoveDrag(new(.95f, y), camera);
                if (speed.Value != speed.Max) throw new Exception("Slider maximum");
                view.Desk.MoveDrag(new(.05f, y), camera);
                view.Desk.EndDrag();
                view.Desk.MoveDrag(new(.95f, y), camera);
                if (speed.Value != speed.Min || view.Desk.Dragging) throw new Exception("Slider release");
                await Task.Delay(180);
                if (!view.PressSurface(ButtonCenter("speedLock")) || speed.Enabled) throw new Exception("Speed toggle");
                await Task.Delay(180);
                if (view.PressSurface(track)) throw new Exception("Disabled slider accepted input");
                if (!view.PressSurface(ButtonCenter("tipsScroll"), -1)) throw new Exception("Wheel routing");
                await Task.Delay(200);
                shot("assets-controls");
                if (!view.PressSurface(ButtonCenter("speedLock")) || !speed.Enabled) throw new Exception("Speed unlock");
                await Task.Delay(150);
                if (!view.PressSurface(ButtonCenter("signList"))) throw new Exception("Catalogue hit target");
                await Wait(() => mainUI.ControlFor("exhibits") != null);
                await Task.Delay(240);
                if (panel.IsVisible || mainUI.ControlFor("selection") is not Avalonia.Controls.TextBlock { FontSize: 18 })
                    throw new Exception("Catalogue theme or button isolation");
                shot("assets-catalogue");
                ((Avalonia.Controls.Button)mainUI.ControlFor("closeCatalogue")!).RaiseEvent(
                    new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
                await Wait(() => mainUI.ControlFor("exhibits") == null && mainUI.ControlFor("selection") == null);
                await Task.Delay(150);
                if (!view.PressSurface(ButtonCenter("signList"))) throw new Exception("Catalogue reopen");
                await Wait(() => mainUI.ControlFor("exhibits") != null);
            }
            if (Program.Args.Contains("--verify-counter"))
            {
                var button = (Avalonia.Controls.Button)mainUI.ControlFor("collect")!;
                var label = (Avalonia.Controls.TextBlock)mainUI.ControlFor("countLabel")!;
                if (label.Text != "已收集 0") throw new Exception("Initial counter");
                for (int i = 1; i <= 3; i++)
                {
                    button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
                    if (label.Text != $"已收集 {i}") throw new Exception("Counter callback");
                }
                await Task.Delay(180);
                shot("counter-clicked");
            }
            if (Program.Args.Contains("--verify-ui-events"))
            {
                var speed = (Avalonia.Controls.Slider)mainUI.ControlFor("speed")!;
                speed.Value = 39;
                if (mainUI.ControlFor("progress") is not Avalonia.Controls.ProgressBar { Value: 39 })
                    throw new Exception("Slider callback did not update the progress indicator");
                var tips = (Avalonia.Controls.CheckBox)mainUI.ControlFor("tips")!;
                tips.IsChecked = false;
                if (mainUI.ControlFor("mission")!.IsVisible) throw new Exception("Toggle callback failed");
                tips.IsChecked = true;
                var start = (Avalonia.Controls.Button)mainUI.ControlFor("apply")!;
                start.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
                if (mainUI.ControlFor("settings")!.IsVisible) throw new Exception("Button callback failed");
                await Task.Delay(150);
                shot("project-ui-applied");
            }
            dock.SetDual(true);
            await Task.Delay(400);
            if (mainUI.IsVisible || dualUI.IsVisible != custom || dualBadge?.IsVisible == true)
                throw new Exception("Unexpected dual game overlays");
            if (Program.Args.Contains("--verify-ui-events") &&
                (dualUI.ControlFor("settings")!.IsVisible || dualUI.ControlFor("progress") is not Avalonia.Controls.ProgressBar { Value: 39 }))
                throw new Exception("UI state lost after switching layout");
            if (Program.Args.Contains("--verify-world-ui") && dualUI.ElementBounds("visitor") == null)
                throw new Exception("Missing dual-view marker");
            shot("project-ui-dual");
            Toggle();
            if (dualUI.Children.Count != 0 || mainUI.Children.Count != 0)
                throw new Exception("Project UI retained on stop");
            if (Program.Args.Contains("--ui-designer") && !Designing)
                throw new Exception("Designer lost after stopping");
        }
        finally { dock.SetDual(dual); }
    }

    // Exercise a project with an editable Code folder, without changing its scene.
    async Task VerifyScripted(Action<string> shot)
    {
        async Task Wait(Func<bool> ready)
        {
            var elapsed = Stopwatch.StartNew();
            while (!ready())
            {
                if (failed || elapsed.Elapsed.TotalSeconds > 25) throw new Exception(status.Text);
                await Task.Delay(16);
            }
        }
        await Wait(() => !compiling && !scriptsPending);
        await extensionTask;
        int target = Array.FindIndex(view.Scene.Items, node => node.Components.Count > 0);
        if (target < 0 || compiler == null) throw new Exception("Expected a scripted scene");
        dock.SetDual(false);
        int sourceIndex = Array.FindIndex(view.Scene.Items, node => node.SnapshotSource != null);
        if (sourceIndex >= 0)
        {
            Select([sourceIndex], false);
            search.Text = "is:prefab";
            await Task.Delay(250);
            if (!visibleNodes.Contains(sourceIndex)) throw new Exception("Snapshot filter");
            shot("scripted-snapshot");
            search.Text = "";
        }
        Select([target], false);
        view.ShowCustomGizmos = true;
        await Task.Delay(350);
        shot("scripted-edit");
        if (Program.Args.Contains("--verify-extensions")) await VerifyExtensions(shot);
        dock.SetDual(true);
        Toggle();
        await Wait(() => view.Game != null && view.Time > 1);
        Pause();
        await Task.Delay(270);
        shot("scripted-dual");
        if (view.Game == null || second?.Game != view.Game) throw new Exception("Missing live preview");
        MaximizePanel(new(3, true));
        await Task.Delay(250);
        shot("scripted-game");
        dock.RestoreMaximized();
        Toggle();
        if (view.Scene != saved) throw new Exception("Play changed authored scene");
    }

    // Called only for a newly created disposable project under Verification.
    internal async void VerifyIteration()
    {
        var dir = Path.Combine(Program.Root, "Verification");
        var report = Path.Combine(dir, "iteration.txt");
        async Task Until(Func<bool> ready)
        {
            var limit = Stopwatch.StartNew();
            while (!ready())
            {
                if (limit.Elapsed.TotalSeconds > 20) throw new Exception("Timeout: " + status.Text);
                await Task.Delay(4);
            }
        }
        try
        {
            if (dock.Dual) dock.SetDual(false);
            await Until(() => !compiling && !scriptsPending);
            if (failed || compiler == null) throw new Exception(status.Text);
            File.WriteAllText(report, "Rider: " + FindRider() + Environment.NewLine);
            var file = Path.Combine(project.Root, "Code", "Sway.cs");
            var source = File.ReadAllText(file);
            var fallback = compiler.BuildIssues(
                $"Sway.cs(5,11): warning CS0219: unused [{RiderProject}]\n{file}(9,14): 错误 CS0103: missing [{RiderProject}]\nCSC : error CS5001: missing entry point").ToArray();
            if (fallback is not [{ Error: false, Line: 5, Column: 11 }, { Error: true, Line: 9, Column: 14 }, { Error: true, File: null }]
                || fallback[0].File != file || fallback[1].File != file)
                throw new Exception("MSBuild locations and severity");
            var scene = new Document([new Node("Sway Test", "Cube")
                { Components = new() { ["Sway"] = new() } }]);
            Edit(scene);
            Select([0], false);
            float Speed() => Playback.Catalog(project.Module)["Sway"]["Speed"];
            foreach (var value in new[] { 3, 5, 6, 8, 4 })
            {
                var elapsed = Stopwatch.StartNew();
                File.WriteAllText(file, source.Replace("Speed { get; set; } = 2;", $"Speed {{ get; set; }} = {value};"));
                await Until(() => Speed() == value && !compiling);
                if (view.Scene != scene || view.Selected != 0 || undo.Count != 1) throw new Exception("Lost scene state");
                File.AppendAllText(report, $"save to updated {elapsed.Elapsed.TotalMilliseconds:F1} ms   {status.Text}\n");
                if (Playback.Icon(project.Module, "Sway")?.Key != "Motion" || Playback.Unit(project.Module, "Sway", "Speed") != "rad/s")
                    throw new Exception("Script metadata lost after reload");
                var frame = view.RenderedFrames;
                elapsed.Restart();
                Toggle();
                await Until(() => view.Game != null && view.GameTab && view.RenderedFrames > frame);
                File.AppendAllText(report, $"F5 to first rendered game frame {elapsed.Elapsed.TotalMilliseconds:F1} ms\n");
                Toggle();
            }
            await Task.Delay(200);
            using (var frameImage = new RenderTargetBitmap(new PixelSize((int)Bounds.Width, (int)Bounds.Height)))
            {
                frameImage.Render(this);
                frameImage.Save(Path.Combine(dir, "script-inspector.png"), new PngBitmapEncoderOptions());
            }
            var snapshot = Path.Combine(project.Root, "Probe.prefab");
            PrefabSnapshot.Capture(view.Scene, view.Scene.Items[0].Id, project.Module).Save(snapshot);
            InstantiatePrefab(snapshot);
            var instance = view.Scene.Items.Last();
            if (instance.SnapshotSource != "Probe.prefab" || !SourceExists(instance.SnapshotSource) ||
                SourceExists("../Probe.prefab") || SourceExists("Absent.prefab"))
                throw new Exception("Snapshot source");
            Restore(undo, redo);
            if (view.Scene != scene) throw new Exception("Snapshot undo");
            File.AppendAllText(report, "PASS snapshot source, missing file, undo\n");
            assets.VerifyFolderCreation();
            File.AppendAllText(report, "PASS project folder creation and duplicate rejection\n");
            await VerifyConsolePanel(file, source, dir);
            File.AppendAllText(report, "PASS console levels, search, collapse, source, error pause, clear and detach\n");
            // A successful build with warnings must still load and keep its location in the console.
            File.WriteAllText(file, "#warning 请检查移动速度是否适合当前关卡\n" + source);
            RequestScripts(false);
            await Until(() => !compiling && !scriptsPending && Speed() == 2);
            bool HasDiagnostic(LogLevel level, string id, int line) => entries.Any(item =>
                item.Level == level && item.Message.Contains(id) && item.File == file && item.Line == line && item.Column > 0);
            if (failed || !HasDiagnostic(LogLevel.Warning, "CS1030", 1)) throw new Exception("Lost Roslyn warning");
            RequestScripts(false);
            await Until(() => !compiling && !scriptsPending);
            if (entries.Count(item => item.Message.Contains("CS1030")) != 1) throw new Exception("Repeated warning on unchanged build");
            var broken = source.Replace("time += deltaSeconds;", "time += missingDelta;");
            int badLine = Array.FindIndex(broken.Split('\n'), line => line.Contains("missingDelta")) + 1;
            File.WriteAllText(file, broken);
            Toggle();
            await Until(() => failed && !compiling && !scriptsPending);
            if (!HasDiagnostic(LogLevel.Error, "CS0103", badLine) || view.Game != null)
                throw new Exception("Lost Roslyn error location");
            await Task.Delay(180);
            using (var frame = new RenderTargetBitmap(new PixelSize((int)Bounds.Width, (int)Bounds.Height)))
            {
                frame.Render(this);
                frame.Save(Path.Combine(dir, "console-diagnostics.png"), new PngBitmapEncoderOptions());
            }
            File.AppendAllText(report, "PASS compiler warning, unchanged check, error location, MSBuild parsing\n");
            File.WriteAllText(file, source.Replace("Speed { get; set; } = 2;", "Speed { get; set; } = 4;"));
            RequestScripts(false);
            await Until(() => !failed && !compiling && !scriptsPending && Speed() == 4);
            File.WriteAllText(file, source.Replace("class Sway", "class Unlinked"));
            Toggle();
            await Until(() => failed && !compiling);
            using (var previous = GameProject.Open(project.Manifest))
                if (!Playback.Catalog(previous.Module).ContainsKey("Sway")) throw new Exception("Invalid DLL not rolled back");
            File.WriteAllText(file, source + "\nTHIS IS NOT VALID C#");
            Toggle();
            await Until(() => failed && !compiling);
            if (view.Game != null || Speed() != 4) throw new Exception("Broken script started");
            File.WriteAllText(file, source);
            Toggle();
            await Until(() => view.Game != null);
            if (Speed() != 2) throw new Exception("Stale script");
            File.WriteAllText(file, source.Replace("Speed { get; set; } = 2;", "Speed { get; set; } = 7;"));
            await Task.Delay(350);
            if (Speed() != 2) throw new Exception("Changed live session");
            Toggle();
            await Until(() => Speed() == 7);
            Restore(undo, redo);
            if (view.Scene.Items.Length != 0) throw new Exception("Undo failed");
            File.AppendAllText(report, "PASS invalid edit, repair, deferred reload, undo\n");
            await VerifyExtensionReload(dir, Until);
            await VerifyTypedInspector(dir, Until);
            File.AppendAllText(report, "PASS typed inspector, copy, reset, paste, multi-edit, undo and live script setter\n");
            await ShowUIDesigner(dir);
            File.AppendAllText(report, "PASS visual UI design and layout roundtrip\n");
            await ShowUIShowcase(dir);
            File.AppendAllText(report, "PASS interactive game UI controls\n");
            await ManagePackages(this, BuildSettings.Load(project.Root), dir);
            File.AppendAllText(report, "PASS optional script, reload, automatic dependencies and conflict\n");
            Environment.Exit(0);
        }
        catch (Exception ex) { File.AppendAllText(report, ex.ToString()); Environment.Exit(2); }
    }
}
