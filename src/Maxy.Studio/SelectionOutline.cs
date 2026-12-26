using System.Numerics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Maxy.Rendering;

namespace Maxy.Studio;

sealed partial class Viewport
{
    WriteableBitmap? outlineBitmap;
    Silhouette? silhouette;

    // Scene-only overlay. Rasterize the same world triangles as picking, including
    // animated parts. Union before dilation keeps tessellation and internal seams invisible.
    void DrawSelectionOutline(DrawingContext c, Matrix4x4 camera, Func<int, Vertex[]> worldVertices)
    {
        if (Selection.Count == 0 || PixelWidth < 2 || PixelHeight < 2) return;
        var size = new PixelSize(PixelWidth, PixelHeight);
        if (outlineBitmap?.PixelSize != size)
        {
            outlineBitmap?.Dispose();
            outlineBitmap = new(size, new(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
            silhouette = new(size.Width, size.Height);
        }
        var shape = silhouette!;
        shape.Reset();
        foreach (var i in Selection)
            if (Valid(i)) shape.Add(worldVertices(i), camera);

        double sx = Bounds.Width / size.Width, sy = Bounds.Height / size.Height;
        var area = shape.Stroke((float)Math.Clamp(1 / sx, .5, 2));
        if (area.Width == 0) return;
        // Transfer only the region occupied by the selection, with a transparent
        // guard around it so bitmap filtering cannot pick up a previous frame.
        using (var buffer = outlineBitmap.Lock())
        {
            for (int y = area.Y; y < area.Bottom; y++)
            {
                shape.ColorRow(area.X, y, area.Width);
                Marshal.Copy(shape.Row, 0, buffer.Address + y * buffer.RowBytes + area.X * 4, area.Width);
            }
        }
        c.DrawImage(outlineBitmap, new Rect(area.X, area.Y, area.Width, area.Height),
            new Rect(area.X * sx, area.Y * sy, area.Width * sx, area.Height * sy));
    }

    sealed class Silhouette
    {
        readonly int width, height;

        public Silhouette(int width, int height)
        {
            this.width = left = width;
            this.height = top = height;
            mask = new byte[width * height];
            Row = new int[width];
        }

        // 255 identifies the mesh interior. A smaller value is an outline band,
        // zero is outside. All pixels are BGRA premultiplied in the destination.
        const byte Body = 255;
        readonly byte[] mask;
        public readonly int[] Row;
        readonly int[] palette = [0, unchecked((int)0x80231505), unchecked((int)0xD0402206),
            unchecked((int)0xFFFF9E27), unchecked((int)0xFFFFB33C)];
        int left, top, right, bottom;
        public byte At(int x, int y) => mask[y * width + x];

        public void Reset()
        {
            for (int y = top; y < bottom; y++)
                mask.AsSpan(y * width + left, right - left).Clear();
            left = width; top = height; right = bottom = 0;
        }

        public void ColorRow(int x, int y, int count)
        {
            var line = mask.AsSpan(y * width + x, count);
            for (int i = 0; i < count; i++)
                Row[i] = line[i] == Body ? 0 : palette[line[i]];
        }

        // Clip in homogeneous coordinates before dividing by W. The Vulkan
        // camera uses Z in [0,W]; a triangle straddling the eye must not wrap.
        static float Distance(Vector4 v, int plane) => plane switch
        {
            0 => v.Z, 1 => v.W - v.Z, 2 => v.W + v.X, 3 => v.W - v.X,
            4 => v.W + v.Y, _ => v.W - v.Y
        };

        static int Outcode(Vector4 v) =>
            (v.Z < 0 ? 1 : 0) | (v.Z > v.W ? 2 : 0) |
            (v.X < -v.W ? 4 : 0) | (v.X > v.W ? 8 : 0) |
            (v.Y < -v.W ? 16 : 0) | (v.Y > v.W ? 32 : 0);

        static int Clip(Span<Vector4> input, Span<Vector4> output, int plane)
        {
            int n = 0;
            var prev = input[^1];
            float d = Distance(prev, plane);
            foreach (var point in input)
            {
                float e = Distance(point, plane);
                if ((d < 0 && e > 0) || (d > 0 && e < 0))
                    output[n++] = Vector4.Lerp(prev, point, d / (d - e));
                if (e >= 0) output[n++] = point;
                prev = point;
                d = e;
            }
            return n;
        }

        Vector2 Pixel(Vector4 v) => new((1 + v.X / v.W) * (width * .5f), (1 - v.Y / v.W) * (height * .5f));

        public void Add(ReadOnlySpan<Vertex> vertices, Matrix4x4 camera)
        {
            // Clipping a convex triangle against six planes yields at most nine edges.
            Span<Vector4> polygon = stackalloc Vector4[10];
            Span<Vector4> temp = stackalloc Vector4[10];
            for (int i = 0; i + 2 < vertices.Length; i += 3)
            {
                var a = polygon[0] = Vector4.Transform(vertices[i].Position, camera);
                var b = polygon[1] = Vector4.Transform(vertices[i + 1].Position, camera);
                var c = polygon[2] = Vector4.Transform(vertices[i + 2].Position, camera);
                var ca = Outcode(a); var cb = Outcode(b); var cc = Outcode(c);
                if ((ca & cb & cc) != 0) continue;
                int count = 3, planes = ca | cb | cc;
                for (int plane = 0; planes != 0 && count >= 3; plane++, planes >>= 1)
                {
                    if ((planes & 1) == 0) continue;
                    count = Clip(polygon[..count], temp, plane);
                    var swap = polygon; polygon = temp; temp = swap;
                }
                if (count < 3) continue;
                var origin = Pixel(polygon[0]);
                for (int j = 2; j < count; j++)
                    Triangle(origin, Pixel(polygon[j - 1]), Pixel(polygon[j]));
            }
        }

        static int Sample(float v, int max) => Math.Clamp((int)MathF.Ceiling(v - .5f), 0, max);

        void Triangle(Vector2 a, Vector2 b, Vector2 c)
        {
            if (a.Y > b.Y) (a, b) = (b, a);
            if (b.Y > c.Y) (b, c) = (c, b);
            if (a.Y > b.Y) (a, b) = (b, a);
            int start = Sample(a.Y, height), end = Sample(c.Y, height);
            static float X(Vector2 p, Vector2 q, float y) => p.X + (q.X - p.X) * ((y - p.Y) / (q.Y - p.Y));
            for (int y = start; y < end; y++)
            {
                float line = y + .5f;
                int x0 = Sample(X(a, c, line), width);
                int x1 = Sample(line < b.Y ? X(a, b, line) : X(b, c, line), width);
                if (x0 > x1) (x0, x1) = (x1, x0);
                if (x0 == x1) continue;
                mask.AsSpan(y * width + x0, x1 - x0).Fill(Body);
                left = Math.Min(left, x0); right = Math.Max(right, x1);
                top = Math.Min(top, y); bottom = Math.Max(bottom, y + 1);
            }
        }

        public PixelRect Stroke(float scale)
        {
            if (right <= left) return default;
            int radius = (int)MathF.Ceiling(3 * scale);
            Span<byte> brush = stackalloc byte[169]; // 13x13 at the Scene view's 2x sample limit.
            int pitch = radius * 2 + 1;
            for (int dy = -radius; dy <= radius; dy++)
                for (int dx = -radius; dx <= radius; dx++)
                {
                    float d = MathF.Sqrt(dx * dx + dy * dy) / scale;
                    brush[(dy + radius) * pitch + dx + radius] =
                        (byte)(d <= 1.5f ? 4 : d <= 2 ? 3 : d <= 2.5f ? 2 : d <= 3 ? 1 : 0);
                }

            for (int y = top; y < bottom; y++)
            {
                for (int x = left; x < right; x++)
                {
                    int i = y * width + x;
                    if (mask[i] != Body) continue;
                    if ((x == 0 || mask[i - 1] == Body) && (x + 1 == width || mask[i + 1] == Body) &&
                        (y == 0 || mask[i - width] == Body) && (y + 1 == height || mask[i + width] == Body)) continue;
                    for (int yy = Math.Max(0, y - radius); yy <= Math.Min(height - 1, y + radius); yy++)
                    {
                        int offset = (yy - y + radius) * pitch + radius - x;
                        for (int xx = Math.Max(0, x - radius); xx <= Math.Min(width - 1, x + radius); xx++)
                        {
                            int index = yy * width + xx;
                            mask[index] = Math.Max(mask[index], brush[offset + xx]);
                        }
                    }
                }
            }

            left = Math.Max(0, left - radius - 2); top = Math.Max(0, top - radius - 2);
            right = Math.Min(width, right + radius + 2); bottom = Math.Min(height, bottom + radius + 2);
            return new(left, top, right - left, bottom - top);
        }
    }

    public void VerifyOutline()
    {
        static Vertex V(float x, float y, float z = .5f) => new(new(x, y, z), Vector3.One);
        static void Check(bool state, string action)
        {
            if (!state) throw new InvalidOperationException("Selection outline check failed: " + action);
        }
        var shape = new Silhouette(64, 64);
        shape.Add([V(-.75f, -.5f), V(-.25f, -.5f), V(-.25f, .5f),
                   V(-.75f, -.5f), V(-.25f, .5f), V(-.75f, .5f)], Matrix4x4.Identity);
        shape.Add([V(.25f, -.5f), V(.75f, -.5f), V(.75f, .5f)], Matrix4x4.Identity);
        var bounds = shape.Stroke(1);
        Check(bounds.X == 3 && bounds.Right == 61, "bounds");
        Check(shape.At(6, 32) == 3 && shape.At(57, 32) == 3, "multi-select");
        Check(shape.At(32, 32) == 0, "disjoint gap");
        for (int y = 16; y < 48; y++)
        {
            shape.ColorRow(8, y, 16);
            Check(shape.Row.AsSpan(0, 16).IndexOfAnyExcept(0) < 0, "interior seam");
        }
        shape.Reset();
        shape.Add([V(-1, -1, -1), V(1, -1, -1), V(0, 1, -1)], Matrix4x4.Identity);
        Check(shape.Stroke(1).Width == 0, "behind near plane");
        shape.Add([V(-1, -1), V(1, -1), V(0, 1, -.5f)], Matrix4x4.Identity);
        shape.Stroke(2);
        Check(shape.At(32, 5) == 0 && shape.At(32, 48) == 255, "near-plane crossing");
    }
}
