using System.Numerics;
using Maxy.Runtime;

namespace Maxy.Studio;

sealed partial class Studio
{
    async Task VerifyGizmos(Action<string> screenshot)
    {
        Viewport.VerifyFrustum();
        var previous = (view.ShowColliders, view.ShowCustomGizmos, view.ShowFrustum, view.Yaw, view.Pitch, view.Distance, view.Target, view.Scene);
        int[] selected = [.. view.Selection];
        var module = project.Module;
        try
        {
            view.ShowFrustum = true;
            view.ShowCustomGizmos = view.ShowColliders = false;
            view.Yaw = 1.16f;
            view.Pitch = .56f;
            view.Distance = 47;
            view.Target = new(0, 4, 0);
            view.InvalidateVisual();
            await Task.Delay(130);
            screenshot("camera-frustum");
            if (view.DrawnWires == 0) throw new Exception("No visible game frustum");
            (view.Yaw, view.Pitch, view.Distance, view.Target) = (previous.Yaw, previous.Pitch, previous.Distance, previous.Target);
            view.ShowFrustum = false;
            if (module is IColliderGizmos)
            {
                view.ShowColliders = true;
                view.InvalidateVisual();
                await Task.Delay(130);
                screenshot("colliders");
                if (view.GizmoError != null) throw new Exception(view.GizmoError);
                if (project.ModuleName is "CubeRun" or "PhysicsPlayground" && view.DrawnWires == 0)
                    throw new Exception("No visible box colliders");
            }
            int target = Array.FindIndex(view.Scene.Items, node => node.Kind == "Torus");
            bool spin = project.ModuleName == "Sandbox" && compiler == null && target >= 0 &&
                Playback.Catalog(module).ContainsKey("Spin");
            if (spin)
            {
                var nodes = view.Scene.Items.ToArray();
                nodes[target] = nodes[target] with { Components = new() { ["Spin"] = new() }, DisabledComponents = [] };
                view.Scene = new(nodes);
                view.ShowCustomGizmos = true;
                Select([target], false);
                await Task.Delay(130);
                screenshot("component-gizmos");
                if (view.GizmoError != null || view.DrawnWires == 0)
                    throw new Exception("Missing component overlay: " + view.GizmoError);
            }
            if (spin || project.ModuleName is "CubeRun" or "PhysicsPlayground")
            {
                using var session = Playback.Start(module, view.Scene);
                session.Step(Vector2.UnitY);
                var lines = new List<GizmoLine>();
                Playback.CollectGizmos(module, view.Scene, session, view.Selection, !spin, spin, lines,
                    message => throw new Exception(message));
                if (lines.Count == 0) throw new Exception("Missing runtime gizmos");
            }
        }
        finally
        {
            (view.ShowColliders, view.ShowCustomGizmos, view.ShowFrustum, view.Yaw, view.Pitch, view.Distance, view.Target, view.Scene) = previous;
            Select(selected, false);
        }
    }
}
