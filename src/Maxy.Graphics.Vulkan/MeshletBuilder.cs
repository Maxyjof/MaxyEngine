using System.Numerics;

namespace Maxy.Rendering;

/// <summary>Builds one coarse cut of a triangle page without moving any open edge.</summary>
internal static class MeshletBuilder
{
    // Each vertex stores its incident faces as a bitset. The page limit is part of
    // the representation, not a reason to truncate a larger mesh.
    public static Vertex[] Simplify(ReadOnlySpan<Vertex> mesh, out float error, float ratio = .5f)
    {
        error = 0;
        if (mesh.Length > 128 * 3 || mesh.Length % 3 != 0)
            throw new ArgumentException("Expected at most 128 whole triangles.", nameof(mesh));
        if (mesh.Length < 12) return [];

        // Weld only identical attributes. A split normal or a material seam then
        // behaves like a page boundary, even if both sides are on the same page.
        Span<int> table = stackalloc int[1024];
        Span<int> indices = stackalloc int[mesh.Length];
        Span<UInt128> incidence = stackalloc UInt128[mesh.Length];
        Span<bool> pinned = stackalloc bool[mesh.Length];
        Span<Vector3> normals = stackalloc Vector3[mesh.Length / 3];
        table.Fill(-1);
        incidence.Clear();
        pinned.Clear();
        for (int i = 0; i < mesh.Length; i++)
        {
            int slot = mesh[i].Position.GetHashCode() & (table.Length - 1);
            while (table[slot] >= 0 && mesh[table[slot]] != mesh[i])
                slot = (slot + 1) & (table.Length - 1);
            if (table[slot] < 0) table[slot] = i;
            indices[i] = table[slot];
            incidence[indices[i]] |= UInt128.One << (i / 3);
        }
        for (int i = 0; i < indices.Length; i += 3)
        {
            int a = indices[i], b = indices[i + 1], c = indices[i + 2];
            var area = Vector3.Cross(mesh[b].Position - mesh[a].Position, mesh[c].Position - mesh[a].Position);
            if (area.LengthSquared() == 0) pinned[a] = pinned[b] = pinned[c] = true;
            else normals[i / 3] = Vector3.Normalize(area);
        }

        for (int i = 0; i < indices.Length; i++)
        {
            int a = indices[i], b = indices[i % 3 == 2 ? i - 2 : i + 1];
            var other = (incidence[a] & incidence[b]) & ~(UInt128.One << (i / 3));
            if (!UInt128.IsPow2(other))
                pinned[a] = pinned[b] = true;
            else
            {
                int neighbor = First(other);
                if (Next(indices, neighbor, b) != a ||
                    Vector3.Dot(normals[i / 3], normals[neighbor]) < .8f)
                    pinned[a] = pinned[b] = true;
            }
        }

        // Prefer short directed contractions. Pin each destination so every
        // original corner moves at most once. Barycentric interpolation bounds
        // every point of its triangle by the largest such displacement.
        int remaining = normals.Length;
        float worstSquared = 0;
        for (int source = 0; source < mesh.Length && remaining > normals.Length * ratio; source++)
        {
            if (pinned[source] || incidence[source] == 0) continue;
            int target = -1;
            float best = float.PositiveInfinity;
            for (var faces = incidence[source]; faces != 0; faces &= faces - 1)
            {
                int candidate = Next(indices, First(faces), source);
                float d = Vector3.DistanceSquared(mesh[source].Position, mesh[candidate].Position);
                if (d <= 0 || !(d < best)) continue;
                if (!Valid(mesh, indices, incidence, normals, source, candidate)) continue;
                target = candidate;
                best = d;
            }
            if (target < 0) continue;
            pinned[target] = true;
            worstSquared = Math.Max(worstSquared, best);
            var removed = incidence[source] & incidence[target];
            for (var faces = incidence[source]; faces != 0; faces &= faces - 1)
            {
                int f = First(faces);
                var triangle = indices.Slice(f * 3, 3);
                if ((removed & (UInt128.One << f)) != 0)
                {
                    foreach (int corner in triangle) incidence[corner] &= ~(UInt128.One << f);
                    triangle.Fill(-1);
                    remaining--;
                }
                else
                {
                    triangle[triangle.IndexOf(source)] = target;
                    incidence[target] |= UInt128.One << f;
                }
            }
            incidence[source] = 0;
        }
        if (remaining == normals.Length) return [];
        var coarse = new Vertex[remaining * 3];
        int written = 0;
        foreach (int i in indices)
            if (i >= 0) coarse[written++] = mesh[i];
        error = MathF.Sqrt(worstSquared);
        return coarse;
    }

    private static int First(UInt128 faces) => (int)UInt128.TrailingZeroCount(faces);

    private static int Next(ReadOnlySpan<int> corners, int face, int vertex)
    {
        int i = face * 3;
        return corners[i] == vertex ? corners[i + 1] : corners[i + 1] == vertex ? corners[i + 2] : corners[i];
    }

    private static bool Valid(ReadOnlySpan<Vertex> mesh, ReadOnlySpan<int> indices,
        ReadOnlySpan<UInt128> incidence, ReadOnlySpan<Vector3> normals, int source, int target)
    {
        var shared = incidence[source] & incidence[target];
        if (UInt128.PopCount(shared) != 2) return false;
        var destination = mesh[target].Position;
        for (var faces = incidence[source] & ~shared; faces != 0; faces &= faces - 1)
        {
            int f = First(faces);
            int a = Next(indices, f, source), b = Next(indices, f, a);
            // Only the opposite vertices of the removed pair can already be
            // linked to both endpoints. Do not create a duplicate triangle.
            if ((incidence[a] & incidence[target]) != 0 && (incidence[a] & shared) == 0 ||
                (incidence[b] & incidence[target]) != 0 && (incidence[b] & shared) == 0 ||
                (incidence[a] & incidence[b] & incidence[target]) != 0) return false;
            var area = Vector3.Cross(mesh[a].Position - destination, mesh[b].Position - destination);
            // Compare to the original normal, even if other corners changed.
            if (!(Vector3.Dot(area, normals[f]) > .8f * area.Length())) return false;
        }
        return true;
    }
}
