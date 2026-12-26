using System.Numerics;
using System.Runtime.InteropServices;

namespace Maxy.Rendering;

/// <summary>A rigid object's contiguous span of world-space triangle vertices in the current frame.</summary>
public readonly record struct ObjectMotion(Guid Id, int First, int Count, Matrix4x4 World);

/// <summary>Optional mesh annotations for modules that return a List of world-space vertices.</summary>
public sealed class MotionMesh(int capacity = 0) : List<Vertex>(capacity)
{
    public List<ObjectMotion> Objects { get; } = [];
    public void BeginFrame()
    {
        Clear();
        Objects.Clear();
    }

    public static ReadOnlySpan<ObjectMotion> Ranges(List<Vertex> mesh) =>
        mesh is MotionMesh annotated ? CollectionsMarshal.AsSpan(annotated.Objects) : [];
}

public sealed unsafe partial class Renderer
{
    // std140: 24 vec4 camera/lighting, one ivec4 header, 192 ivec4 spans, 192 mat4 transforms.
    // This stays below Vulkan's guaranteed 16 KiB uniform buffer range.
    public const int MaxMotionObjects = 192;
    private const int UniformBytes = 400 + MaxMotionObjects * 80;
    private Dictionary<Guid, (int Slot, ObjectMotion Object)> priorMotion = new(), nextMotion = new();
    public int MotionObjectCount => priorMotion.Count;
    public int MovingObjectCount { get; private set; }
    public bool ShowMotionHistory { get; set; }

    private void PrepareMotion(ReadOnlySpan<ObjectMotion> objects, int vertices)
    {
        MovingObjectCount = 0;
        nextMotion.Clear();
        int* header = (int*)((byte*)uniforms.Address + 384);
        header[0] = 0;
        header[1] = ShowMotionHistory && screenActive && Lighting.Denoise ? 1 : 0;
        // Virtual pages are reordered. Never apply source vertex offsets to that stream.
        if (!screenActive || !Lighting.Denoise || Geometry.Active)
        {
            priorMotion.Clear();
            return;
        }
        int* ranges = header + 4;
        var transforms = (Matrix4x4*)(ranges + MaxMotionObjects * 4);
        int last = 0;
        int count = Math.Min(objects.Length, MaxMotionObjects);
        for (int i = 0; i < count; i++)
        {
            var obj = objects[i];
            if (obj.First < last || obj.First % 3 != 0 || obj.Count <= 0 || obj.Count % 3 != 0 ||
                obj.Count > vertices - obj.First || obj.Id == Guid.Empty || !nextMotion.TryAdd(obj.Id, (i, obj)))
                throw new ArgumentException("Motion objects need unique IDs and ordered, non-overlapping triangle spans.");

            last = obj.First + obj.Count;
            ranges[0] = obj.First;
            ranges[1] = last;
            ranges[2] = -1;
            ranges[3] = 0;
            if (ScreenHistoryLength > 0 && priorMotion.TryGetValue(obj.Id, out var previous) &&
                previous.Object.Count == obj.Count && Matrix4x4.Invert(obj.World, out var inverse))
            {
                var delta = inverse * previous.Object.World;
                float determinant = delta.GetDeterminant();
                if (float.IsFinite(determinant) && MathF.Abs(determinant) > 1e-10f)
                {
                    ranges[2] = previous.Slot;
                    if (obj.World != previous.Object.World)
                    {
                        transforms[i] = delta;
                        ranges[3] = 1;
                        MovingObjectCount++;
                    }
                }
            }
            ranges += 4;
        }
        header[0] = count;
        (priorMotion, nextMotion) = (nextMotion, priorMotion);
    }
}
