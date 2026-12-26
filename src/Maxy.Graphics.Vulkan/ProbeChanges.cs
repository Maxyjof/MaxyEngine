using System.Numerics;

namespace Maxy.Rendering;

internal static class ProbeChanges
{
    // One uint covers a row of 32 metre-wide blocks, each containing 4x4x4 voxels.
    const int Width = 32, Height = 16, Depth = 32, Rows = Height * Depth;
    const int VoxelRow = Width * 4, VoxelSlice = VoxelRow * Height * 4;
    const int CellCount = VoxelSlice * Depth * 4;

    internal static int Collect(ReadOnlySpan<uint> before, ReadOnlySpan<uint> after,
        Vector3 sun, bool shadows, Span<uint> indices, Span<uint> upload, out int bytes)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(before.Length, CellCount);
        ArgumentOutOfRangeException.ThrowIfLessThan(after.Length, CellCount);
        ArgumentOutOfRangeException.ThrowIfLessThan(indices.Length, Rows * Width);
        bytes = 0;
        Span<uint> changed = stackalloc uint[Rows];
        Span<uint> casters = stackalloc uint[Rows];
        changed.Clear();
        casters.Clear();
        int count = 0;
        for (int i = 0; i < CellCount; i += VoxelRow)
        {
            var a = before.Slice(i, VoxelRow);
            var b = after.Slice(i, VoxelRow);
            if (a.SequenceEqual(b)) continue;
            b.CopyTo(upload.Slice(i, VoxelRow));
            bytes += VoxelRow * sizeof(uint);
            int row = i / (VoxelSlice * 4) * Height + i % VoxelSlice / (VoxelRow * 4);
            uint old = changed[row], mask = old, occlusion = casters[row];
            for (int x = 0; x < VoxelRow; x++)
            {
                if (a[x] == b[x]) continue;
                uint bit = 1u << (x / 4);
                mask |= bit;
                // Shadow tests use occupancy only. Recoloring a wall casts no new shadow.
                if (shadows && (a[x] == 0 || b[x] == 0)) occlusion |= bit;
            }
            changed[row] = mask;
            casters[row] = occlusion;
            count += BitOperations.PopCount(mask ^ old);
            if (count > Rows * Width / 3)
            {
                after[(i + VoxelRow)..CellCount].CopyTo(upload[(i + VoxelRow)..]);
                bytes += (CellCount - i - VoxelRow) * sizeof(uint);
                return Rows * Width;
            }
        }
        if (count == 0) return 0;
        if (shadows && casters.ContainsAnyExcept(0u))
            AddReceivers(casters, sun, after, changed);

        // probe.comp reaches 24 * 0.92 * 0.25 = 5.52 m. Add half the diagonal
        // of a 1 m block. Integer offsets within 6.39 m have squared distance <= 40.
        Span<uint> dirty = stackalloc uint[Rows];
        dirty.Clear();
        Span<uint> horizontal = stackalloc uint[7];
        for (int row = 0; row < Rows; row++)
        {
            uint bits = changed[row];
            if (bits == 0) continue;
            int y = row % Height, z = row / Height;
            horizontal[0] = bits;
            for (int k = 1; k <= 6; k++)
                horizontal[k] = horizontal[k - 1] | bits << k | bits >> k;
            for (int dz = Math.Max(-z, -6); dz <= Math.Min(Depth - 1 - z, 6); dz++)
            for (int dy = Math.Max(-y, -6); dy <= Math.Min(Height - 1 - y, 6); dy++)
            {
                int r2 = 40 - dz * dz - dy * dy;
                if (r2 >= 0) dirty[row + dz * Height + dy] |= horizontal[(int)MathF.Sqrt(r2)];
            }
        }
        int total = 0;
        for (int row = 0; row < Rows; row++)
            for (uint mask = dirty[row]; mask != 0; mask &= mask - 1)
                indices[total++] = (uint)(row * Width + BitOperations.TrailingZeroCount(mask));
        return total;
    }

    static void AddReceivers(ReadOnlySpan<uint> casters, Vector3 sun, ReadOnlySpan<uint> cells, Span<uint> changed)
    {
        Span<uint> candidates = stackalloc uint[Rows];
        candidates.Clear();
        // Sweep backwards along the 12 m shadow segment with 1 m steps.
        // Per-axis slack: caster half block .5, receiver voxel center .375,
        // normal bias .26, half step .5. Round outwards before clipping the volume.
        const float pad = 1.64f;
        for (int step = 0; step <= 12; step++)
        {
            Vector3 shift = -sun * step;
            int x0 = (int)MathF.Ceiling(shift.X - pad), x1 = (int)MathF.Floor(shift.X + pad);
            int y0 = (int)MathF.Ceiling(shift.Y - pad), y1 = (int)MathF.Floor(shift.Y + pad);
            int z0 = (int)MathF.Ceiling(shift.Z - pad), z1 = (int)MathF.Floor(shift.Z + pad);
            for (int row = 0; row < Rows; row++)
            {
                uint mask = casters[row];
                if (mask == 0) continue;
                int y = row % Height, z = row / Height;
                uint bits = 0;
                for (int dx = x0; dx <= x1; dx++) bits |= dx < 0 ? mask >> -dx : mask << dx;
                for (int j = Math.Max(0, z + z0); j <= Math.Min(Depth - 1, z + z1); j++)
                for (int k = Math.Max(0, y + y0); k <= Math.Min(Height - 1, y + y1); k++)
                    candidates[j * Height + k] |= bits;
            }
        }

        // Only a solid surface can receive a shadow. Deleted surfaces are already dirty.
        for (int row = 0; row < Rows; row++)
        {
            int offset = 4 * ((row / Height) * VoxelSlice + (row % Height) * VoxelRow);
            for (uint mask = candidates[row] & ~changed[row]; mask != 0; mask &= mask - 1)
            {
                int x = BitOperations.TrailingZeroCount(mask);
                if (Occupied(cells, offset + x * 4)) changed[row] |= 1u << x;
            }
        }
    }

    static bool Occupied(ReadOnlySpan<uint> cells, int start)
    {
        for (int z = 0; z < 4; z++)
        for (int y = 0; y < 4; y++)
            if (cells.Slice(start + z * VoxelSlice + y * VoxelRow, 4).ContainsAnyExcept(0u)) return true;
        return false;
    }
}
