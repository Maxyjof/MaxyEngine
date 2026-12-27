using System.Numerics;

namespace Maxy.Runtime;

/// <summary>Continuous panel coordinates measured from the upper left. The bottom-right edge is (width,height).</summary>
public readonly record struct UiSurfaceHit(Vector2 UV, Vector2 Pixels, Vector3 Position, float Distance, bool FrontFace);

/// <summary>Opt-in game sessions receive primary presses on the game image, after the HUD's hit testing.</summary>
public interface IUiSurfaceInput
{
    bool PressSurface(Vector2 viewportUv, Matrix4x4 camera);
}

/// <summary>
/// Centered local XY rectangle. Size is measured in local scene units, Pixels in logical UI units.
/// Local +Z is the front even when X or Y is mirrored. A double-sided back uses the same UVs as the front.
/// </summary>
public readonly record struct UiSurface(Matrix4x4 World, Vector2 Size, Vector2 Pixels, bool DoubleSided = false)
{
    public Vector3 Point(Vector2 uv) =>
        Vector3.Transform(new Vector3((uv.X - .5f) * Size.X, (.5f - uv.Y) * Size.Y, 0), World);

    /// <summary>
    /// Unproject a top-left-origin point in the rendered image, excluding letterboxing.
    /// The ray starts on the near plane. Use that same origin for scene occlusion tests.
    /// </summary>
    public static bool TryRay(Vector2 viewportUv, Matrix4x4 viewProjection, out Vector3 origin, out Vector3 direction)
    {
        origin = direction = default;
        if (!(viewportUv.X is >= 0 and <= 1 && viewportUv.Y is >= 0 and <= 1) ||
            !Matrix4x4.Invert(viewProjection, out var inverse)) return false;
        var clip = new Vector4(2 * viewportUv.X - 1, 1 - 2 * viewportUv.Y, 0, 1);
        var near = Vector4.Transform(clip, inverse);
        // A homogeneous difference avoids division by far.W for an infinite far plane.
        clip.Z = 1;
        var far = Vector4.Transform(clip, inverse);
        if (!(near.W > 0 && float.IsFinite(near.W))) return false;
        var start = new Vector3(near.X, near.Y, near.Z) / near.W;
        var delta = new Vector3(far.X, far.Y, far.Z) - start * far.W;
        var length = delta.Length();
        if (!Finite(start) || !(length > 0 && float.IsFinite(length))) return false;
        origin = start;
        direction = delta / length;
        return true;
    }

    /// <summary>Pick inside the camera frustum. maxDistance is the nearest occluder distance from the near plane.</summary>
    public bool TryPick(Vector2 viewportUv, Matrix4x4 viewProjection, out UiSurfaceHit hit,
        float maxDistance = float.PositiveInfinity)
    {
        hit = default;
        if (!TryRay(viewportUv, viewProjection, out var origin, out var direction) ||
            !TryHit(origin, direction, out var candidate, maxDistance)) return false;
        var clip = Vector4.Transform(new Vector4(candidate.Position, 1), viewProjection);
        if (!(clip.W > 0 && float.IsFinite(clip.W) && clip.Z >= 0 && clip.Z <= clip.W)) return false;
        hit = candidate;
        return true;
    }

    /// <summary>Pick with any world-space ray. Distances use scene units regardless of ray length and panel scale.</summary>
    public bool TryHit(Vector3 origin, Vector3 direction, out UiSurfaceHit hit, float maxDistance = float.PositiveInfinity)
    {
        hit = default;
        var length = direction.Length();
        if (!(maxDistance >= 0 && length > 0 && float.IsFinite(length)) || !Finite(origin) ||
            !Positive(Size) || !Positive(Pixels) ||
            World.M14 != 0 || World.M24 != 0 || World.M34 != 0 || World.M44 != 1 ||
            !Matrix4x4.Invert(World, out var inverse)) return false;

        direction /= length;
        var start = Vector3.Transform(origin, inverse);
        // Preserve the parameter of the normalized world ray under nonuniform scale and shear.
        var delta = Vector3.TransformNormal(direction, inverse);
        if (!Finite(start) || !Finite(delta) || delta.Z == 0 || (!DoubleSided && delta.Z > 0)) return false;
        var distance = -start.Z / delta.Z;
        if (!(distance >= 0 && distance <= maxDistance && float.IsFinite(distance))) return false;
        var local = start + delta * distance;
        var uv = new Vector2(.5f + local.X / Size.X, .5f - local.Y / Size.Y);
        const float edge = 1e-6f;
        if (!(uv.X is >= -edge and <= 1 + edge && uv.Y is >= -edge and <= 1 + edge)) return false;
        uv = Vector2.Clamp(uv, Vector2.Zero, Vector2.One);
        var position = origin + direction * distance;
        if (!Finite(position)) return false;
        hit = new(uv, uv * Pixels, position, distance, delta.Z < 0);
        return true;
    }

    static bool Finite(Vector3 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
    static bool Positive(Vector2 size) => size.X > 0 && float.IsFinite(size.X) && size.Y > 0 && float.IsFinite(size.Y);
}

/// <summary>One textured panel, front-facing by default. Increment SurfaceRevision after changing its content.</summary>
public interface IUiSurfaceSource
{
    UiSurface Surface { get; }
    GameUI.Root SurfaceUI { get; }
    int SurfaceRevision { get; }
}

/// <summary>Ordered panels. When depths tie the last visible panel wins. Takes precedence over IUiSurfaceSource.</summary>
public interface IUiSurfaceGroup
{
    IReadOnlyList<IUiSurfaceSource> Surfaces { get; }
}
