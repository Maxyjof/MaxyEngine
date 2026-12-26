using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Maxy.Rendering;

public sealed unsafe partial class Renderer
{
    // The archive retains bounds and coarse cuts in RAM. Detail vertices are fetched
    // by offset in response to GPU feedback.
    public string? GeometryCacheDirectory { get; set; } = Path.Combine(Path.GetTempPath(), "Maxy", "Geometry-v4");
    public string? GeometryArchivePath { get; private set; }
    public bool GeometryCacheHit { get; private set; }
    private DetailStream? details;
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

    private sealed record Build(Meshlet[] Pages, FileStream? Archive, bool Hit, int Length)
    {
        public string? Path { get; init; } = Archive?.Name;
    }

    private void CancelBuild()
    {
        if (buildCancellation == null) return;
        buildCancellation.Cancel();
        buildCancellation.Dispose();
        buildCancellation = null;
        if (pendingBuild != null)
            _ = pendingBuild.ContinueWith(t =>
            {
                if (t.IsCompletedSuccessfully) t.Result.Archive?.Dispose();
                else _ = t.Exception;
            }, TaskScheduler.Default);
        pendingBuild = null;
    }

    private Build? PollBuild()
    {
        if (pendingBuild is not { IsCompleted: true } completed) return null;
        pendingBuild = null;
        buildCancellation!.Dispose();
        buildCancellation = null;
        return completed.GetAwaiter().GetResult();
    }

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
                    return ReadArchive(archive, source, token);
                }
                // The cache is disposable. Never delete arbitrary files from a caller's directory.
                // When full, keep new geometry in memory and leave existing content reusable.
                const long maxBytes = 1L << 30;
                long used = new DirectoryInfo(directory).EnumerateFiles("*.mxg").Sum(file => file.Length);
                if (used + 4L * source.Length * sizeof(Vertex) > maxBytes) archive = null;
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
                    // The index and pinned cuts are contiguous: the first frame reads
                    // a compact prefix without scanning the full-detail region.
                    long detailStart = 16;
                    for (int i = 0; i < pages.Length; i++)
                    {
                        int coarse = pages[i].Coarse.Length;
                        detailStart += 80 + (long)(coarse == 0 ? Math.Min(PageSize, source.Length - i * PageSize) : coarse) * sizeof(Vertex);
                    }
                    output.Write(detailStart);
                    for (int i = 0; i < pages.Length; ++i)
                    {
                        token.ThrowIfCancellationRequested();
                        ref var p = ref pages[i];
                        int start = i * PageSize;
                        var raw = source.AsSpan(start, Math.Min(PageSize, source.Length - start));
                        output.Write(SHA256.HashData(MemoryMarshal.AsBytes(raw)));
                        output.Write(p.Low.X); output.Write(p.Low.Y); output.Write(p.Low.Z);
                        output.Write(p.High.X); output.Write(p.High.Y); output.Write(p.High.Z);
                        output.Write(p.Error); output.Write(p.MidError); output.Write(p.FineError);
                        output.Write(p.Coarse.Length); output.Write(p.MidCount); output.Write(p.FineCount);
                        output.Write(MemoryMarshal.AsBytes(p.Coarse.Length == 0 ? raw : p.Coarse.AsSpan()));
                    }
                    if (file.Position != detailStart) throw new InvalidDataException("Invalid geometry index size.");
                    for (int i = 0; i < pages.Length; ++i)
                    {
                        token.ThrowIfCancellationRequested();
                        ref var p = ref pages[i];
                        if (p.Coarse.Length == 0) continue;
                        int start = i * PageSize;
                        var raw = source.AsSpan(start, Math.Min(PageSize, source.Length - start));
                        p.Offset = file.Position;
                        output.Write(MemoryMarshal.AsBytes(p.Middle.AsSpan()));
                        output.Write(MemoryMarshal.AsBytes(p.Fine.AsSpan()));
                        output.Write(MemoryMarshal.AsBytes(raw));
                    }
                }
                token.ThrowIfCancellationRequested();
                // Bind this exact archive before concurrent writers can replace its path.
                var handle = OpenArchive(temp);
                try
                {
                    File.Move(temp, archive, true);
                    return new(pages, handle, false, source.Length) { Path = archive };
                }
                catch { handle.Dispose(); throw; }
            }
            catch (Exception e) when (CacheError(e)) { /* Read-only disk: retain RAM fallback. */ }
            finally
            {
                try { File.Delete(temp); }
                catch (Exception e) when (CacheError(e)) { }
            }
        }
        foreach (ref var page in pages.AsSpan()) page.Offset = 0;
        return new(pages, null, false, source.Length);
    }

    private static bool CacheError(Exception e) => e is IOException or InvalidDataException or UnauthorizedAccessException;
    private const int Magic = 0x3447584D; // MXG4

    private static FileStream OpenArchive(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 65536, FileOptions.RandomAccess | FileOptions.Asynchronous);

    private static Build ReadArchive(string path, Vertex[]? verify, CancellationToken token)
    {
        var file = OpenArchive(path);
        try { return ReadIndex(file, verify, token); }
        catch { file.Dispose(); throw; }
    }

    private static Build ReadIndex(FileStream file, Vertex[]? verify, CancellationToken token)
    {
        using var reader = new BinaryReader(file, System.Text.Encoding.UTF8, leaveOpen:true);
        if (reader.ReadInt32() != Magic) throw new InvalidDataException("Unknown geometry archive.");
        int length = reader.ReadInt32();
        if (length <= 0 || length % 3 != 0 || length > 65535 * 64 * PageSize || file.Length < (long)length * sizeof(Vertex))
            throw new InvalidDataException("Invalid geometry size.");
        if (verify != null && verify.Length != length) throw new InvalidDataException("Unexpected source length.");
        long detailStart = reader.ReadInt64(), offset = detailStart;
        if (detailStart < 16 || detailStart > file.Length) throw new InvalidDataException("Invalid geometry index.");
        var pages = new Meshlet[(length - 1) / PageSize + 1];
        Span<byte> expected = stackalloc byte[32];
        Span<byte> actual = stackalloc byte[32];
        for (int i = 0; i < pages.Length; ++i)
        {
            ref var p = ref pages[i];
            token.ThrowIfCancellationRequested();
            file.ReadExactly(expected);
            p.Low = new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            p.High = new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            p.Error = reader.ReadSingle();
            p.MidError = reader.ReadSingle();
            p.FineError = reader.ReadSingle();
            int coarse = reader.ReadInt32();
            p.MidCount = reader.ReadInt32();
            p.FineCount = reader.ReadInt32();
            int full = Math.Min(PageSize, length - i * PageSize);
            if (coarse < 0 || coarse >= full || coarse % 3 != 0 ||
                p.MidCount < 0 || p.MidCount >= full || p.MidCount % 3 != 0 ||
                p.MidCount > 0 && (coarse == 0 || p.MidCount <= coarse) ||
                p.FineCount < 0 || p.FineCount >= full || p.FineCount % 3 != 0 ||
                p.FineCount > 0 && (p.MidCount == 0 || p.FineCount <= p.MidCount) ||
                !float.IsFinite(p.Error) || !float.IsFinite(p.MidError) || !float.IsFinite(p.FineError) ||
                p.Error < p.MidError || p.MidError < p.FineError || p.FineError < 0)
                throw new InvalidDataException("Invalid geometry detail levels.");
            p.Coarse = new Vertex[coarse == 0 ? full : coarse];
            file.ReadExactly(MemoryMarshal.AsBytes(p.Coarse.AsSpan()));
            if (coarse != 0)
            {
                p.Offset = offset;
                offset += (long)(p.MidCount + p.FineCount + full) * sizeof(Vertex);
            }
            p.Slot = -1;
            p.Dirty = true;
            if (verify != null)
            {
                var source = verify.AsSpan(i * PageSize, full);
                SHA256.HashData(MemoryMarshal.AsBytes(source), actual);
                if (!actual.SequenceEqual(expected)) UpdateMeshlet(ref p, source);
            }
        }
        if (file.Position != detailStart || offset != file.Length) throw new InvalidDataException("Geometry archive length mismatch.");
        return new(pages, file, true, length);
    }

    private bool Ready(int index, in Meshlet page) =>
        page.Offset == 0 || details!.Ready(index, page.Requested);

    private void CopyPage(int index, in Meshlet page, ReadOnlySpan<Vertex> source, Span<Vertex> target)
    {
        if (page.Offset != 0)
        {
            details!.Take(index, page.Level).CopyTo(MemoryMarshal.AsBytes(target));
            geometryReads++;
        }
        else if (page.Level == 1) page.Middle.AsSpan().CopyTo(target);
        else if (page.Level == 2) page.Fine.AsSpan().CopyTo(target);
        else source.CopyTo(target);
    }

    private void Prefetch(int available)
    {
        if (details == null) return;
        details.BeginFrame();
        for (int i = 0; i < meshlets.Length; i++)
        {
            ref var p = ref meshlets[i];
            if (p.Requested == 0 || p.Slot >= 0 && p.Level == p.Requested) continue;
            if (p.Slot < 0 && available-- <= 0) continue;
            if (p.Offset == 0) continue;
            int skip = p.Requested switch { 1 => 0, 2 => p.MidCount, _ => p.MidCount + p.FineCount };
            int count = p.Requested switch
            {
                1 => p.MidCount, 2 => p.FineCount,
                _ => Math.Min(PageSize, archiveLength - i * PageSize)
            };
            details.Request(i, p.Requested, p.Offset + (long)skip * sizeof(Vertex), count * sizeof(Vertex));
        }
        details.EndFrame();
    }
}

// Only the render thread touches this dictionary. Each asynchronous read captures
// its archive handle and byte range, never a Vulkan resource or mutable meshlet.
internal sealed class DetailStream(FileStream file, int capacity) : IDisposable
{
    private sealed record Read(Task<byte[]> Data)
    {
        public bool Wanted;
    }

    private readonly Dictionary<(int Page, int Level), Read> reads = [];
    private readonly List<(int Page, int Level)> expired = [];
    private readonly CancellationTokenSource stop = new();
    private readonly SemaphoreSlim parallel = new(8);
    private readonly Microsoft.Win32.SafeHandles.SafeFileHandle handle = file.SafeFileHandle;
    public int Count => reads.Count;

    public bool Ready(int page, int level) =>
        reads.TryGetValue((page, level), out var read) && read.Data.IsCompleted;

    public byte[] Take(int page, int level)
    {
        if (!reads.Remove((page, level), out var read) || !read.Data.IsCompleted)
            throw new InvalidOperationException("Geometry detail not available");
        return read.Data.GetAwaiter().GetResult();
    }

    public void BeginFrame()
    {
        foreach (var read in reads.Values) read.Wanted = false;
    }

    public void Request(int page, int level, long offset, int bytes)
    {
        var key = (page, level);
        if (reads.TryGetValue(key, out var prior)) prior.Wanted = true;
        else if (reads.Count < capacity)
            reads.Add(key, new(ReadAsync(offset, bytes, stop.Token)) { Wanted = true });
    }

    public void EndFrame()
    {
        expired.Clear();
        foreach (var (key, read) in reads)
        {
            if (read.Wanted || !read.Data.IsCompleted) continue;
            _ = read.Data.Exception;
            expired.Add(key);
        }
        foreach (var key in expired) reads.Remove(key);
    }

    private async Task<byte[]> ReadAsync(long offset, int bytes, CancellationToken token)
    {
        await parallel.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var buffer = GC.AllocateUninitializedArray<byte>(bytes);
            int done = 0;
            while (done < bytes)
            {
                int n = await RandomAccess.ReadAsync(handle, buffer.AsMemory(done), offset + done, token)
                    .ConfigureAwait(false);
                if (n == 0) throw new EndOfStreamException("Truncated geometry detail page");
                done += n;
            }
            return buffer;
        }
        finally { parallel.Release(); }
    }

    public void Dispose() => _ = DrainAsync();

    private async Task DrainAsync()
    {
        await stop.CancelAsync().ConfigureAwait(false);
        try { await Task.WhenAll(reads.Values.Select(r => r.Data)).ConfigureAwait(false); }
        catch (Exception) { /* Outstanding pages belong to a discarded scene. */ }
        finally
        {
            file.Dispose();
            parallel.Dispose();
            stop.Dispose();
        }
    }
}
