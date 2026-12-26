using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Maxy.Rendering;

/// <summary>Signed L-infinity distance in blocks to the nearest opposite occupancy.
/// Outside is empty. A positive distance d permits skipping at most (d - 1) * 4
/// voxels along a unit ray regardless of the starting point in the block.</summary>
internal static class BlockDistance
{
    const int Width = 32, Height = 16, Depth = 32, Rows = Height * Depth;
    const int Block = 4, Stride = Width * Block, Slice = Stride * Height * Block;

    public static void Build(ReadOnlySpan<uint> voxels, Span<int> signed)
    {
        voxels = voxels[..(Slice * Depth * Block)];
        signed = signed[..(Width * Rows)];
        // One SIMD lane group spans exactly one block in X.
        var groups = MemoryMarshal.Cast<uint, Vector128<uint>>(voxels);
        Span<uint> solid = stackalloc uint[Rows];
        solid.Clear();
        bool any = false;
        for (int i = 0; i < voxels.Length; i += Stride)
        {
            if (!voxels.Slice(i, Stride).ContainsAnyExcept(0u)) continue;
            int row = i / (Slice * Block) * Height + i % Slice / (Stride * Block);
            uint bits = solid[row];
            if (bits == uint.MaxValue) continue;
            any = true;
            var line = groups.Slice(i / Block, Width);
            for (int x = 0; x < Width; x++)
                if (line[x] != Vector128<uint>.Zero) bits |= 1u << x;
            solid[row] = bits;
        }
        if (!any)
        {
            signed.Fill(64);
            return;
        }

        Span<uint> empty = stackalloc uint[Rows];
        for (int i = 0; i < Rows; i++) empty[i] = ~solid[i];
        Expand(solid, signed, 1);
        Expand(empty, signed, -1);
    }

    static void Expand(Span<uint> reached, Span<int> signed, int sign)
    {
        // Each separable 3x3x3 dilation advances the Chebyshev front by one.
        // For interior distances, seed the outside of all six faces as empty.
        uint outside = sign < 0 ? uint.MaxValue : 0u;
        Span<uint> xy = stackalloc uint[Rows];
        for (int d = 1; d < Width; d++)
        {
            for (int i = 0; i < Rows; i++)
            {
                uint bits = reached[i] |
                    (i % Height == 0 ? outside : reached[i - 1]) |
                    (i % Height == Height - 1 ? outside : reached[i + 1]);
                xy[i] = bits | (bits << 1) | (bits >> 1) | (outside & 0x80000001u);
            }
            uint all = uint.MaxValue;
            for (int i = 0; i < Rows; i++)
            {
                uint bits = xy[i] | (i < Height ? outside : xy[i - Height]) |
                    (i >= Rows - Height ? outside : xy[i + Height]);
                for (uint added = bits & ~reached[i]; added != 0; added &= added - 1)
                    signed[i * Width + BitOperations.TrailingZeroCount(added)] = d * sign;
                reached[i] = bits;
                all &= bits;
            }
            if (all == uint.MaxValue) break;
        }
    }
}
