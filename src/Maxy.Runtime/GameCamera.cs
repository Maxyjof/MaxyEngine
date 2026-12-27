using System.Numerics;

namespace Maxy.Runtime;

/// <summary>Optional game-module view. Return the combined view and projection or default for the standard lens.</summary>
public interface IGameCamera
{
    Matrix4x4 Projection(Document scene, IPlaySession? game, float aspect);

    /// <summary>Start editing this document in an orthographic XZ view, with -Z up.</summary>
    bool TopDownEditor(Document scene) => false;

    /// <summary>Optional orbit framing for the initial scene view and Reset. Angles in radians.</summary>
    (Vector3 Target, float Yaw, float Pitch, float Distance)? EditorOrbit(Document scene) => null;
}

/// <summary>Optional play-session input. Angles are in radians, positive to the right and up.</summary>
public interface ILookInput
{
    void Look(float yawDelta, float pitchDelta);
}

/// <summary>Shared projection and input conventions for the standalone player and Studio.</summary>
public static class GameCamera
{
    public static Matrix4x4 Projection(IGameModule module, Document scene, IPlaySession? game, float aspect)
    {
        if (module is IGameCamera camera)
        {
            var state = Playback.VisualState(scene, game);
            var matrix = camera.Projection(state.Scene, state.Game, aspect);
            if (matrix != default) return matrix;
        }
        return DefaultProjection(aspect);
    }

    public static Matrix4x4 DefaultProjection(float aspect)
    {
        const float yaw = .13f, pitch = 1.02f;
        aspect = Math.Max(.1f, aspect);
        var back = new Vector3(MathF.Sin(yaw) * MathF.Cos(pitch), MathF.Sin(pitch), MathF.Cos(yaw) * MathF.Cos(pitch));
        var eye = back * (19 * Math.Max(1, 1.42f / aspect));
        return Matrix4x4.CreateLookAt(eye, Vector3.Zero, Vector3.UnitY)
            * Matrix4x4.CreatePerspectiveFieldOfView(.77f, aspect, .08f, 300);
    }

    public static ILookInput? LookTarget(Document scene, IPlaySession? game) =>
        game is { Result: null } ? Playback.VisualState(scene, game).Game as ILookInput : null;

    public static void Drag(ILookInput target, double dx, double dy)
    {
        const float radiansPerDip = .005f;
        target.Look((float)dx * radiansPerDip, (float)-dy * radiansPerDip);
    }
}
