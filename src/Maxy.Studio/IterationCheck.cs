using Maxy.Runtime;
using System.Diagnostics;

namespace Maxy.Studio;

sealed partial class Studio
{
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
                var frame = view.RenderedFrames;
                elapsed.Restart();
                Toggle();
                await Until(() => view.Game != null && view.GameTab && view.RenderedFrames > frame);
                File.AppendAllText(report, $"F5 to first rendered game frame {elapsed.Elapsed.TotalMilliseconds:F1} ms\n");
                Toggle();
            }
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
            Environment.Exit(0);
        }
        catch (Exception ex) { File.AppendAllText(report, ex.ToString()); Environment.Exit(2); }
    }
}
