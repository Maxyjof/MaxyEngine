using System.Numerics;

namespace Maxy.Rendering;

/// <summary>Rebuild the local GI volume from the same world-space triangles as the geometry pass.</summary>
internal static class Voxelizer
{
    private static readonly Vector3 Size = new(128, 64, 128);
    private static readonly Vector3 Stride = new(1, 128, 128 * 64);

    internal static void Fill(ReadOnlySpan<Vertex> mesh, Span<uint> cells, Vector3 center, float scale)
    {
        cells = cells[..(128 * 64 * 128)];
        cells.Clear();
        Vector3 origin = center - new Vector3(16,8,16) * scale;
        float density = 4 / scale;
        for (int i = 0; i <= mesh.Length - 3; i += 3)
        {
            Vector3 a = (mesh[i].Position - origin) * density;
            Vector3 b = (mesh[i + 1].Position - origin) * density;
            Vector3 c = (mesh[i + 2].Position - origin) * density;
            var min = Vector3.Min(a, Vector3.Min(b, c));
            var max = Vector3.Max(a, Vector3.Max(b, c));
            if (max.X < 0 || max.Y < 0 || max.Z < 0 || min.X >= 128 || min.Y >= 64 || min.Z >= 128) continue;
            var n = Vector3.Cross(b - a, c - a);
            var abs = Vector3.Abs(n);
            if (!float.IsFinite(abs.X + abs.Y + abs.Z)) continue;

            // Project along the dominant normal. Both slopes are at most one, so each
            // projected square touches at most three depth cells, even for near-vertical walls.
            int w = abs.Y > abs.X ? 1 : 0;
            if (abs.Z > abs[w]) w = 2;
            if (abs[w] < 1e-12f) continue;
            int u = w == 0 ? 1 : 0;
            int v = 3 - w - u;
            int su = (int)Stride[u], sv = (int)Stride[v], sw = (int)Stride[w];
            var color = (mesh[i].Color + mesh[i + 1].Color + mesh[i + 2].Color) / 3;
            if (!float.IsFinite(color.X + color.Y + color.Z)) continue;
            // Top byte encodes an unoriented normal (dominant axis and two slopes).
            // Zero means empty. 255 is reserved for emissive material.
            int sn = (int)MathF.Round(n[u]/n[w] * 4) + 4;
            int tn = (int)MathF.Round(n[v]/n[w] * 4) + 4;
            uint packed = (color.X > 1.01f ? 255u : (uint)(1 + w * 81 + sn + 9 * tn)) << 24;
            // Only diffuse albedo contributes to probe bounce. Keep emissive cells independent.
            if (color.X <= 1.01f)
                color *= 1 - Math.Clamp((mesh[i].Metallic + mesh[i + 1].Metallic + mesh[i + 2].Metallic) / 3, 0, 1);
            color = Vector3.Clamp(color, Vector3.Zero, Vector3.One) * 255 + new Vector3(.5f);
            packed |= (uint)color.X | (uint)color.Y << 8 | (uint)color.Z << 16;

            if (a[v] > b[v]) (a, b) = (b, a);
            if (b[v] > c[v]) (b, c) = (c, b);
            if (a[v] > b[v]) (a, b) = (b, a);
            float du = -n[u] / n[w], dv = -n[v] / n[w];
            float half = .5f * (MathF.Abs(du) + MathF.Abs(dv));
            int end = Cell(c[v], Size[v]);
            int near = Cell(min[w], Size[w]), far = Cell(max[w], Size[w]);

            // Clip the three projected edges against each row strip. Testing just cell
            // centers misses thin surfaces, while iterating the full 3D AABB is cubic.
            for (int y = Cell(a[v], Size[v]); y <= end; y++)
            {
                float left = float.PositiveInfinity, right = float.NegativeInfinity;
                Include(a[u], a[v], c[u], c[v], y, ref left, ref right);
                if (y <= b[v]) Include(a[u], a[v], b[u], b[v], y, ref left, ref right);
                if (y + 1 >= b[v]) Include(b[u], b[v], c[u], c[v], y, ref left, ref right);
                if (right < 0 || left >= Size[u]) continue;
                int last = Cell(right, Size[u]);
                float depth = a[w] + (y + .5f - a[v]) * dv;
                for (int x = Cell(left, Size[u]); x <= last; x++)
                {
                    float z = depth + (x + .5f - a[u]) * du;
                    int lo = Math.Clamp((int)MathF.Floor(z - half), near, far);
                    int hi = Math.Clamp((int)MathF.Floor(z + half), near, far);
                    int index = x * su + y * sv + lo * sw;
                    for (int k = lo; k <= hi; k++, index += sw)
                    {
                        // Keep a small emitter visible even if a wall shares its cell.
                        if (cells[index] < 0xFF000000 || packed >= 0xFF000000) cells[index] = packed;
                    }
                }
            }
        }
    }

    private static int Cell(float x, float extent) => (int)Math.Clamp(x, 0, extent - 1);

    private static void Include(float x0, float y0, float x1, float y1, int y, ref float left, ref float right)
    {
        float slope = y0 < y1 ? (x1 - x0) / (y1 - y0) : 0;
        float a = y <= y0 ? x0 : x0 + (y - y0) * slope;
        float b = y + 1 >= y1 ? x1 : x0 + (y + 1 - y0) * slope;
        left = MathF.Min(left, MathF.Min(a, b));
        right = MathF.Max(right, MathF.Max(a, b));
    }
}
