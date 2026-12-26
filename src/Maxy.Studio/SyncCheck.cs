using Avalonia.Input;

namespace Maxy.Studio;

sealed partial class Studio
{
    async Task VerifySyncedViews(Action<string> screenshot)
    {
        if (second == null) throw new Exception("Missing game view");
        int selected = Array.FindIndex(view.Scene.Items, n => n.Kind is "Violet" or "Visitor" or "Player");
        if (selected >= 0) Select([selected], false);
        Toggle();
        if (view.Game == null) throw new Exception(status.Text);
        keys.Add(Key.W);
        await Task.Delay(350);
        keys.Clear();
        Pause();
        await VerifyBodyInspector(screenshot);
        await Task.Delay(200);
        screenshot("synced");
        void Check()
        {
            if (view.LastRevision == 0 || view.LastRevision != second.LastRevision || view.Time != second.Time ||
                view.Game != second.Game || view.TriangleCount != second.TriangleCount)
                throw new Exception($"Views diverged: {view.LastRevision}/{second.LastRevision} at {view.Time}/{second.Time}");
        }
        Check();
        long first = view.LastRevision;
        OneStep();
        await Task.Delay(160);
        Check();
        if (view.LastRevision <= first) throw new Exception("Single step did not update both views");
        Pause();
        await VerifyDualGameTools(screenshot);
        await VerifyProfiler(screenshot);
        Pause();
        await Task.Delay(180);
        Check();
    }
}
