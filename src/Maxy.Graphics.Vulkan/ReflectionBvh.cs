using System.Numerics;
using Silk.NET.Vulkan;

namespace Maxy.Rendering;

public sealed unsafe partial class Renderer
{
    // Matches std430 in bvh.glsl. Preorder means the left child follows its parent.
    // A leaf encodes ~triangleIndex in Axis, and optionally a second triangle in Right.
    private struct ReflectionNode
    {
        public Vector3 Min;
        public int Axis;
        public Vector3 Max;
        public int Right;
    }

    private HostBuffer reflectionBvh;
    private Vector3[] bvhPositions = [];
    private ReflectionNode[] bvhNodes = [];
    private float bvhBuildCost;

    private void DisposeBvh()
    {
        if (reflectionBvh.Handle.Handle != 0) Release(ref reflectionBvh);
        bvhPositions = [];
        bvhNodes = [];
    }

    private void PrepareBvh(ReadOnlySpan<Vertex> mesh)
    {
        int triangles = mesh.Length / 3;
        int nodeCount = Math.Max(1, 2 * ((triangles + 1) / 2) - 1);
        ulong bytes = (ulong)nodeCount * (ulong)sizeof(ReflectionNode);
        if (bytes > storageLimit) throw new NotSupportedException("Reflection BVH exceeds the GPU storage range.");
        bool rebuild = bvhPositions.Length != mesh.Length || bvhNodes.Length == 0;
        if (!rebuild)
        {
            int i = 0;
            while (i < mesh.Length && mesh[i].Position == bvhPositions[i]) i++;
            if (i == mesh.Length) return;
        }

        if (reflectionBvh.Size < bytes)
        {
            var buffer = NewBuffer(bytes, BufferUsageFlags.StorageBufferBit);
            if (reflectionBvh.Handle.Handle != 0) Release(ref reflectionBvh);
            reflectionBvh = buffer;
        }
        if (rebuild)
        {
            bvhNodes = new ReflectionNode[nodeCount];
            bvhPositions = new Vector3[mesh.Length];
        }
        for (int i = 0; i < mesh.Length; ++i) bvhPositions[i] = mesh[i].Position;

        // Refit moving geometry in linear time. Large surface growth indicates that
        // the old partition no longer groups nearby triangles (e.g. a scene swap).
        if (triangles == 0) bvhNodes[0].Axis = 3;
        else if (rebuild || RefitBvh() > 1.8f * bvhBuildCost)
        {
            var order = new int[triangles];
            var centers = new Vector3[triangles];
            for (int i = 0; i < triangles; ++i)
            {
                order[i] = i;
                centers[i] = (bvhPositions[i*3] + bvhPositions[i*3+1] + bvhPositions[i*3+2]) / 3;
            }
            Partition(0, order, centers);
            bvhBuildCost = RefitBvh();
        }
        bvhNodes.CopyTo(new Span<ReflectionNode>(reflectionBvh.Address, nodeCount));
    }

    private void Partition(int index, Span<int> ids, Vector3[] centers)
    {
        ref var node = ref bvhNodes[index];
        if (ids.Length <= 2)
        {
            node.Axis = ~ids[0];
            node.Right = ids.Length == 2 ? ids[1] : -1;
            return;
        }
        Vector3 min = centers[ids[0]], max = min;
        foreach (int id in ids)
        {
            min = Vector3.Min(min, centers[id]);
            max = Vector3.Max(max, centers[id]);
        }
        Vector3 size = max - min;
        int axis = size.X >= size.Y ? 0 : 1;
        if (size.Z > size[axis]) axis = 2;
        // Halve the number of leaves. All but the final leaf hold two triangles.
        int leftSize = ((ids.Length + 1) / 4) * 2;
        SplitAtMedian(ids, centers, axis, leftSize);
        node.Axis = axis;
        node.Right = index + leftSize;
        Partition(index + 1, ids[..leftSize], centers);
        Partition(node.Right, ids[leftSize..], centers);
    }

    // Select a median without sorting the rest of each subtree. Limit bad pivots
    // for ordered or adversarial geometry, then sort only the unresolved range.
    private static void SplitAtMedian(Span<int> ids, Vector3[] centers, int axis, int split)
    {
        int lo = 0, hi = ids.Length - 1;
        for (int pass = 0; pass < 20; pass++)
        {
            int i = lo, j = hi;
            float pivot = centers[ids[(lo + hi) / 2]][axis];
            while (i <= j)
            {
                while (centers[ids[i]][axis] < pivot) i++;
                while (centers[ids[j]][axis] > pivot) j--;
                if (i > j) break;
                (ids[i], ids[j]) = (ids[j], ids[i]);
                i++;
                j--;
            }
            if (split <= j) hi = j;
            else if (split > i) lo = i;
            else return;
        }
        SortRange(ids[lo..(hi+1)], centers, axis);
    }

    private static void SortRange(Span<int> ids, Vector3[] centers, int axis) =>
        ids.Sort((a, b) => centers[a][axis].CompareTo(centers[b][axis]));

    private float RefitBvh()
    {
        float cost = 0;
        for (int i = bvhNodes.Length - 1; i >= 0; i--)
        {
            ref var node = ref bvhNodes[i];
            if (node.Axis < 0)
            {
                TriangleBounds(~node.Axis, out node.Min, out node.Max);
                if (node.Right >= 0)
                {
                    TriangleBounds(node.Right, out var min, out var max);
                    node.Min = Vector3.Min(node.Min, min);
                    node.Max = Vector3.Max(node.Max, max);
                }
            }
            else
            {
                ref var left = ref bvhNodes[i + 1];
                ref var right = ref bvhNodes[node.Right];
                node.Min = Vector3.Min(left.Min, right.Min);
                node.Max = Vector3.Max(left.Max, right.Max);
            }
            Vector3 e = node.Max - node.Min;
            cost += e.X * e.Y + e.X * e.Z + e.Y * e.Z;
        }
        return cost;
    }

    private void TriangleBounds(int id, out Vector3 min, out Vector3 max)
    {
        int i = id * 3;
        Vector3 a = bvhPositions[i], b = bvhPositions[i+1], c = bvhPositions[i+2];
        min = Vector3.Min(a, Vector3.Min(b, c));
        max = Vector3.Max(a, Vector3.Max(b, c));
    }
}
