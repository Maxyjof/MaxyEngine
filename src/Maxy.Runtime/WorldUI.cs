using System.Numerics;

namespace Maxy.Runtime;

/// <summary>World markers are screen overlays. Coordinates are relative to the rendered image, excluding letterboxing.</summary>
public static class WorldUI
{
    public static bool TryProject(Vector3 world, Matrix4x4 viewProjection, out Vector2 uv)
    {
        uv = default;
        var p = Vector4.Transform(new Vector4(world, 1), viewProjection);
        if (!(p.W > 0 && float.IsFinite(p.W) && MathF.Abs(p.X) <= p.W && MathF.Abs(p.Y) <= p.W &&
              p.Z >= 0 && p.Z <= p.W)) return false;

        uv = new(.5f + .5f * (p.X / p.W), .5f - .5f * (p.Y / p.W));
        return true;
    }
}
