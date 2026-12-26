using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Maxy.Rendering;

public sealed unsafe partial class Renderer
{
    // The archive retains bounds and coarse cuts in RAM. Medium and original
    // vertices are fetched by offset only when the preceding GPU frame requests them.
    public string? GeometryCacheDirectory { get; set; } = Path.Combine(Path.GetTempPath(), "Maxy", "Geometry-v2");
    public string? GeometryArchivePath { get; private set; }
    public bool GeometryCacheHit { get; private set; }
    private FileStream? geometryArchive;
    private string? drawingArchive;
    private Task<Build>? pendingBuild;
    private CancellationTokenSource? buildCancellation;
    private const int AsyncPages = 256;

    // Only the primary view can currently consume an archive directly. Passes that
    // process off-screen triangles require the original geometry.
    public void DrawGeometryArchive(string path, Matrix4x4 camera, float distance, bool grid,
        int w, int h, nint dest, int pitch)
    {
        if (!Lighting.VirtualGeometry || !SupportsVirtualGeometry || Lighting.RealtimeGI ||
            Lighting.Reflections || Lighting.Shadows || distance < 0)
            throw new InvalidOperationException("Archive draw requires virtual geometry without shadows, reflections or GI.");
        drawingArchive = Path.GetFullPath(path);
        try { DrawFrame(default, null, camera, distance, grid, w, h, dest, pitch, false); }
        finally { drawingArchive = null; }
    }

    private sealed record Build(Meshlet[] Pages, string? Path, bool Hit, int Length);

    private static Build PreparePages(Vertex[] source, string? directory, CancellationToken token)
    {
        string? archive = null;
        if (directory != null)
        {
            try
            {
                Directory.CreateDirectory(directory);
                // Actor vertices often follow the static scenery and vary even on the
                // first frame. Use a prefix to find candidates, then check every page.
                var prefix = source.AsSpan(0, source.Length - source.Length / 4);
                var key = source.Length + "-" + Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(prefix)));
                archive = Path.Combine(directory, key + ".mxg");
                if (File.Exists(archive))
                {
                    using var input = OpenArchive(archive);
                    var cached = ReadArchive(input, source);
                    if (cached.Length == source.Length) return cached;
                }
                // The cache is disposable. Never delete arbitrary files from a caller's directory.
                // When full, keep new geometry in memory and leave existing content reusable.
                const long maxBytes = 1L << 30;
                long used = new DirectoryInfo(directory).EnumerateFiles("*.mxg").Sum(file => file.Length);
                if (used + 3L * source.Length * sizeof(Vertex) > maxBytes) archive = null;
            }
            catch (Exception e) when (CacheError(e)) { /* Rebuild a missing or invalid cache. */ }
        }

        var pages = new Meshlet[(source.Length - 1) / PageSize + 1];
        Parallel.For(0, pages.Length, new ParallelOptions
        {
            CancellationToken = token, MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 6)
        }, i =>
        {
            int start = i * PageSize;
            pages[i].Slot = -1;
            UpdateMeshlet(ref pages[i], source.AsSpan(start, Math.Min(PageSize, source.Length - start)));
        });
        if (archive != null)
        {
            string temp = archive + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536))
                using (var output = new BinaryWriter(file))
                {
                    output.Write(Magic);
                    output.Write(source.Length);
                    for (int i = 0; i < pages.Length; ++i)
                    {
                        token.ThrowIfCancellationRequested();
                        ref var p = ref pages[i];
                        int start = i * PageSize;
                        var raw = source.AsSpan(start, Math.Min(PageSize, source.Length - start));
                        output.Write(SHA256.HashData(MemoryMarshal.AsBytes(raw)));
                        output.Write(p.Low.X); output.Write(p.Low.Y); output.Write(p.Low.Z);
                        output.Write(p.High.X); output.Write(p.High.Y); output.Write(p.High.Z);
                        output.Write(p.Error); output.Write(p.MidError);
                        output.Write(p.Coarse.Length); output.Write(p.MidCount);
                        output.Write(MemoryMarshal.AsBytes(p.Coarse.AsSpan()));
                        p.Offset = file.Position;
                        output.Write(MemoryMarshal.AsBytes(p.Middle.AsSpan()));
                        output.Write(MemoryMarshal.AsBytes(raw));
                    }
                }
                File.Move(temp, archive, true);
                return new(pages, archive, false, source.Length);
            }
            catch (Exception e) when (CacheError(e)) { /* Read-only disk: retain RAM fallback. */ }
            finally
            {
                try { File.Delete(temp); }
                catch (Exception e) when (CacheError(e)) { }
            }
        }
        return new(pages, null, false, source.Length);
    }

    private static bool CacheError(Exception e) => e is IOException or InvalidDataException or UnauthorizedAccessException;
    private const int Magic = 0x3247584D; // MXG2

    private static FileStream OpenArchive(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 1, FileOptions.RandomAccess);

    private static Build ReadArchive(FileStream file, Vertex[]? verify = null)
    {
        using var reader = new BinaryReader(file, System.Text.Encoding.UTF8, leaveOpen:true);
        if (reader.ReadInt32() != Magic) throw new InvalidDataException("Unknown geometry archive.");
        int length = reader.ReadInt32();
        if (length <= 0 || length % 3 != 0 || length > 65535 * 64 * PageSize || file.Length < (long)length * sizeof(Vertex))
            throw new InvalidDataException("Invalid geometry size.");
        if (verify != null && verify.Length != length) throw new InvalidDataException("Unexpected source length.");
        var pages = new Meshlet[(length - 1) / PageSize + 1];
        Span<byte> expected = stackalloc byte[32];
        Span<byte> actual = stackalloc byte[32];
        for (int i = 0; i < pages.Length; ++i)
        {
            ref var p = ref pages[i];
            file.ReadExactly(expected);
            p.Low = new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            p.High = new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            p.Error = reader.ReadSingle();
            p.MidError = reader.ReadSingle();
            int coarse = reader.ReadInt32();
            p.MidCount = reader.ReadInt32();
            int full = Math.Min(PageSize, length - i * PageSize);
            if (coarse < 0 || coarse >= full || coarse % 3 != 0 ||
                p.MidCount < 0 || p.MidCount >= full || p.MidCount % 3 != 0 ||
                p.MidCount > 0 && (coarse == 0 || p.MidCount <= coarse))
                throw new InvalidDataException("Invalid geometry detail levels.");
            p.Coarse = new Vertex[coarse];
            file.ReadExactly(MemoryMarshal.AsBytes(p.Coarse.AsSpan()));
            p.Offset = file.Position;
            if (coarse == 0)
            {
                p.Coarse = new Vertex[full];
                file.ReadExactly(MemoryMarshal.AsBytes(p.Coarse.AsSpan()));
            }
            file.Position = p.Offset + (long)(p.MidCount + full) * sizeof(Vertex);
            p.Slot = -1;
            p.Dirty = true;
            if (verify != null)
            {
                var source = verify.AsSpan(i * PageSize, full);
                SHA256.HashData(MemoryMarshal.AsBytes(source), actual);
                if (!actual.SequenceEqual(expected)) UpdateMeshlet(ref p, source);
            }
        }
        if (file.Position != file.Length) throw new InvalidDataException("Geometry archive length mismatch.");
        return new(pages, file.Name, true, length);
    }

    private void CopyPage(ref Meshlet page, ReadOnlySpan<Vertex> source, Span<Vertex> target)
    {
        if (page.Offset != 0 && geometryArchive != null)
        {
            geometryArchive.Position = page.Offset + (page.Level == 2 ? page.MidCount * sizeof(Vertex) : 0);
            geometryArchive.ReadExactly(MemoryMarshal.AsBytes(target));
            geometryReads++;
        }
        else if (page.Level == 1) page.Middle.AsSpan().CopyTo(target);
        else source.CopyTo(target);
    }
}
