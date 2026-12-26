using System.Numerics;
using Maxy.Rendering;
using Maxy.Runtime;

namespace Maxy.Studio;

// Both cameras consume the same simulation snapshot. Copy because modules may reuse
// their output buffer for thumbnails and picking between viewport draws.
sealed class SceneFrame
{
    IPlaySession? session;
    Document? document;
    double time;
    Vertex[] buffer = [];
    int count;
    ObjectMotion[] ranges = [];
    int rangeCount;
    public ReadOnlySpan<ObjectMotion> Motion => ranges.AsSpan(0, rangeCount);
    public long Revision { get; private set; }

    public void Reset() { session = null; document = null; count = 0; }

    public Span<Vertex> Read(IGameModule module, Document scene, IPlaySession current, double at)
    {
        if (session != current || !ReferenceEquals(document, scene) || time != at)
        {
            var mesh = Playback.Build(module, scene, current, (float)at);
            if (buffer.Length < mesh.Count) buffer = new Vertex[Math.Max(buffer.Length * 2, mesh.Count)];
            mesh.CopyTo(buffer);
            var objects = MotionMesh.Ranges(mesh);
            if (ranges.Length < objects.Length) ranges = new ObjectMotion[objects.Length];
            objects.CopyTo(ranges);
            rangeCount = objects.Length;
            count = mesh.Count;
            session = current;
            document = scene;
            time = at;
            Revision++;
        }
        return buffer.AsSpan(0, count);
    }
}

sealed partial class Viewport
{
    internal SceneFrame FrameData { get; init; } = new();
    internal long LastRevision { get; private set; }
    readonly Dictionary<int, Vertex[]> objects = [];
    Document? geometryDoc;
    double geometryTime;
    IPlaySession? geometryGame;
    internal Vertex[] WorldVertices(int index)
    {
        if (!ReferenceEquals(Scene, geometryDoc) || geometryGame != Game || geometryTime != Time)
        {
            objects.Clear();
            geometryDoc = Scene;
            geometryTime = Time;
            geometryGame = Game;
        }
        if (objects.TryGetValue(index, out var cached)) return cached;
        var (state, session) = Playback.VisualState(Scene, Game);
        if (module is ISceneGeometry provider)
            return objects[index] = provider.WorldVertices(state, session, (float)Time, index);
        var node = state.Items[index];
        // A root-only preview also captures module-owned offsets (e.g. legacy Sandbox).
        if (session != null && node.Parent == null)
            return objects[index] = module.Build(new Document([node]), session, (float)Time, true).ToArray();
        var matrix = state.Matrix(node);
        var vertices = PreviewGeometry(node.Kind).ToArray();
        for (int i = 0; i < vertices.Length; i++)
            vertices[i] = new Vertex(Vector3.Transform(vertices[i].Position, matrix), vertices[i].Color);
        return objects[index] = vertices;
    }

    Vector3 SceneCenter(int index)
    {
        var mesh = WorldVertices(index);
        if (mesh.Length == 0) return new(float.NaN);
        Vector3 min = mesh[0].Position, max = min;
        foreach (var vertex in mesh)
        {
            min = Vector3.Min(min, vertex.Position);
            max = Vector3.Max(max, vertex.Position);
        }
        return (min + max) * .5f;
    }

    void ClearGeometry()
    {
        FrameData.Reset();
        geometryDoc = null;
        geometryGame = null;
        objects.Clear();
        drawn = null;
    }
}
