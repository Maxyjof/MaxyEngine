using System.Numerics;
using System.Runtime.InteropServices;
using Silk.NET.Vulkan;

namespace Maxy.Rendering;

/// <summary>Per-frame primary-view counts. ResidentBytes includes the pinned cut, page
/// slots and GPU command buffers, excluding other passes and driver allocation padding.</summary>
public readonly record struct GeometryStats(bool Active, int Meshlets, int Visible, int Triangles,
    int DrawCalls, int ResidentPages, long ResidentBytes, int Misses, int Fallbacks, int Uploads, int Evictions);

public sealed unsafe partial class Renderer
{
    private const int PageSize = 128 * 3;
    private const int UploadBudget = 64;
    private uint geometryDrawLimit;
    private HostBuffer geometryVertices, geometryMetadata, geometryCommands;
    private Meshlet[] meshlets = [];
    private Vertex[] geometrySource = [];
    private StaticMesh? geometrySnapshot;
    private int[] slots = [];
    private int geometryDraws;
    private bool geometryChanged, fullStreamCached;

    public bool SupportsVirtualGeometry => supportsCompute;
    public bool GeometryPending { get; private set; }
    public GeometryStats Geometry { get; private set; }

    private struct Meshlet
    {
        public Vector3 Low, High;
        public float Error;
        public Vertex[] Coarse;
        public int Slot;
        public bool Requested, Dirty;
    }

    // std430 Cluster and Command in geometry.comp.
    private readonly record struct Cluster(Vector3 Low, float Error, Vector3 High, int Count,
        int First, int CoarseCount, int DetailFirst, int Reserved);
    private readonly record struct Command(int Count, int Instances, int First, int StartInstance,
        int Requested, int Missing, int Pad0, int Pad1);

    private void ReleaseGeometry()
    {
        Release(ref geometryMetadata);
        Release(ref geometryCommands);
        Release(ref geometryVertices);
        meshlets = [];
        geometrySource = [];
        geometrySnapshot = null;
        slots = [];
        GeometryPending = fullStreamCached = false;
    }

    private void DisposeGeometry()
    {
        DisposeGeometryDispatch();
        ReleaseGeometry();
    }

    private static void UpdateMeshlet(ref Meshlet page, ReadOnlySpan<Vertex> source)
    {
        page.Low = page.High = source[0].Position;
        foreach (var v in source)
        {
            page.Low = Vector3.Min(page.Low, v.Position);
            page.High = Vector3.Max(page.High, v.Position);
        }
        page.Coarse = MeshletBuilder.Simplify(source, out page.Error);
        page.Dirty = true;
    }

    // The previous GPU feedback is complete at this point. Preserve all requested slots.
    // Prefer empty slots, then evict only pages that the previous frame didn't need.
    private (int uploads, int evictions) StreamPages()
    {
        int uploads = 0, evictions = 0, next = 0;
        for (int pass = 0; pass < 2 && uploads < UploadBudget; pass++)
        {
            int slot = 0;
            for (; next < meshlets.Length && uploads < UploadBudget; next++)
            {
                ref var page = ref meshlets[next];
                if (!page.Requested || page.Slot >= 0 || page.Coarse.Length == 0) continue;
                while (slot < slots.Length && slots[slot] >= 0 &&
                    (pass == 0 || meshlets[slots[slot]].Requested)) slot++;
                if (slot == slots.Length) break;
                if (slots[slot] >= 0)
                {
                    meshlets[slots[slot]].Slot = -1;
                    evictions++;
                }
                slots[slot] = next;
                page.Slot = slot++;
                page.Dirty = true;
                uploads++;
            }
        }
        return (uploads, evictions);
    }

    // Returns whether shadows, reflections or ordinary drawing still require the full stream.
    private bool PrepareGeometry(ReadOnlySpan<Vertex> mesh, StaticMesh? snapshot, bool preview)
    {
        GeometryPending = false;
        int count = (mesh.Length + PageSize - 1) / PageSize;
        if (!Lighting.VirtualGeometry || preview || !SupportsVirtualGeometry || mesh.IsEmpty ||
            mesh.Length % 3 != 0 || count > 65535 * 64 || (long)count * sizeof(Cluster) > storageLimit)
        {
            if (meshlets.Length != 0) ReleaseGeometry();
            Geometry = new(false, 0, 0, mesh.Length / 3, mesh.IsEmpty ? 0 : 1, 0, 0, 0, 0, 0, 0);
            return true;
        }

        bool reset = mesh.Length != geometrySource.Length || (snapshot == null && geometrySnapshot != null);
        if (reset)
        {
            ReleaseGeometry();
            meshlets = new Meshlet[count];
            geometrySource = snapshot?.Data ?? new Vertex[mesh.Length];
            geometryMetadata = NewBuffer((ulong)count * (ulong)sizeof(Cluster), BufferUsageFlags.StorageBufferBit);
            geometryCommands = NewBuffer((ulong)count * GeometryCommandStride,
                BufferUsageFlags.StorageBufferBit | BufferUsageFlags.IndirectBufferBit);
        }

        bool same = snapshot != null && snapshot == geometrySnapshot;
        if (snapshot != null) geometrySource = snapshot.Data;
        geometrySnapshot = snapshot;
        geometryChanged = false;
        int baseSize = 0, candidates = 0;
        bool repack = reset;
        for (int i = 0; i < count; i++)
        {
            ref var page = ref meshlets[i];
            int start = i * PageSize, size = Math.Min(PageSize, mesh.Length - start);
            var source = mesh.Slice(start, size);
            var cached = geometrySource.AsSpan(start, size);
            if (!same && (snapshot != null || reset || !MemoryMarshal.AsBytes(source).SequenceEqual(MemoryMarshal.AsBytes(cached))))
            {
                int oldSize = reset ? 0 : page.Coarse.Length;
                if (reset) page.Slot = -1;
                UpdateMeshlet(ref page, source);
                if (snapshot == null) source.CopyTo(cached);
                repack |= oldSize != page.Coarse.Length;
                geometryChanged = true;
                if (page.Coarse.Length == 0 && page.Slot >= 0)
                {
                    slots[page.Slot] = -1;
                    page.Slot = -1;
                }
            }
            if (page.Coarse.Length != 0) candidates++;
            baseSize += page.Coarse.Length == 0 ? size : page.Coarse.Length;
        }

        int capacity = Math.Min(Lighting.GeometryPages, candidates);
        if (slots.Length != capacity)
        {
            slots = new int[capacity];
            Array.Fill(slots, -1);
            foreach (ref var page in meshlets.AsSpan()) page.Slot = -1;
            repack = true;
        }
        ulong bytes = (ulong)(baseSize + capacity * PageSize) * (ulong)sizeof(Vertex);
        if (geometryVertices.Size != bytes)
        {
            Release(ref geometryVertices);
            geometryVertices = NewBuffer(bytes, BufferUsageFlags.VertexBufferBit);
            repack = true;
        }

        var (uploads, evictions) = StreamPages();
        var dst = (Vertex*)geometryVertices.Address;
        var metadata = (Cluster*)geometryMetadata.Address;
        int offset = 0, resident = 0;
        for (int i = 0; i < count; i++)
        {
            ref var page = ref meshlets[i];
            int start = i * PageSize;
            var source = mesh.Slice(start, Math.Min(PageSize, mesh.Length - start));
            var coarse = page.Coarse.Length == 0 ? source : page.Coarse;
            int detail = page.Slot < 0 ? -1 : baseSize + page.Slot * PageSize;
            if (detail >= 0) resident++;
            if (repack || page.Dirty)
            {
                coarse.CopyTo(new Span<Vertex>(dst + offset, coarse.Length));
                if (detail >= 0) source.CopyTo(new Span<Vertex>(dst + detail, source.Length));
                page.Dirty = false;
            }
            metadata[i] = new(page.Low, page.Error, page.High, source.Length, offset, coarse.Length, detail, 0);
            offset += coarse.Length;
        }
        long memory = (long)(geometryVertices.Size + geometryMetadata.Size + geometryCommands.Size);
        Geometry = new(true, count, 0, 0, 0, resident, memory, 0, 0, uploads, evictions);
        return Lighting.Shadows || Lighting.Reflections;
    }

    private void ReadGeometryFeedback()
    {
        var commands = (Command*)geometryCommands.Address;
        int visible = 0, triangles = 0, misses = 0, pinned = 0;
        for (int i = 0; i < meshlets.Length; i++)
        {
            ref var page = ref meshlets[i];
            var command = commands[i];
            page.Requested = command.Requested != 0;
            if (page.Requested && page.Slot >= 0) pinned++;
            visible += command.Instances;
            triangles += command.Count / 3;
            misses += command.Missing;
        }
        GeometryPending = misses > 0 && pinned < slots.Length;
        Geometry = Geometry with { Visible = visible, Triangles = triangles, DrawCalls = geometryDraws,
            Misses = misses, Fallbacks = misses };
    }
}
