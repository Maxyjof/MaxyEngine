using System.Numerics;
using static System.MathF;

namespace Maxy.Studio;

// The scene camera is represented by a pivot and an eye-to-pivot distance.
// Flythrough rotates around the eye. Orbit intentionally preserves the pivot.
internal static class SceneNavigation
{
    public static Vector3 Back(float yaw, float pitch) => new(Sin(yaw) * Cos(pitch), Sin(pitch), Cos(yaw) * Cos(pitch));
    public static Vector3 Right(float yaw) => new(Cos(yaw), 0, -Sin(yaw));
    public static float EyeDistance(float distance, float aspect) => distance * Max(1, 1.42f / Max(.1f, aspect));

    public static void Look(ref Vector3 target, ref float yaw, ref float pitch, float radius,
        float dx, float dy, float sensitivity, bool invert)
    {
        var old = Back(yaw, pitch);
        yaw = IEEERemainder(yaw - dx * .004f * sensitivity, Tau);
        pitch = Math.Clamp(pitch + dy * .004f * sensitivity * (invert ? -1 : 1), -1.569f, 1.569f);
        target += (old - Back(yaw, pitch)) * radius;
    }

    public static Vector3 Motion(float yaw, float pitch, int right, int up, int forward, float speed, bool boost, float dt)
    {
        var move = Right(yaw) * right + Vector3.UnitY * up - Back(yaw, pitch) * forward;
        if (move.LengthSquared() < 1e-8f) return Vector3.Zero;
        return Vector3.Normalize(move) * (speed * (boost ? 3f : 1f) * Math.Clamp(dt, 0, .1f));
    }
}
