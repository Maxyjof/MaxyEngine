using Maxy.Networking;

namespace Maxy.Runtime;

/// <summary>Single-slot asynchronous staging for a client's next scene. Call on the simulation thread.</summary>
public sealed class MapLoader(string projectRoot) : IDisposable
{
    private record Result(ProjectMap? Map, Exception? Error);
    private CancellationTokenSource? source;
    private Task<Result>? pending;
    private MapOffer requested;
    private bool speculative;
    private bool disposed;
    public int Loads { get; private set; }
    public int PrefetchHits { get; private set; }
    public bool IsPrepared => pending is { IsCompletedSuccessfully: true } && pending.Result.Map != null;

    public void Prefetch(MapOffer offer) => Begin(offer, true);

    private void Begin(MapOffer offer, bool warmup)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (pending != null && requested == offer) return;
        Cancel();
        requested = offer;
        speculative = warmup;
        Loads++;
        source = new();
        var token = source.Token;
        string root = projectRoot;
        pending = Task.Run(async () =>
        {
            try { return new Result(await ProjectMap.ReadAsync(root, offer, token).ConfigureAwait(false), null); }
            catch (Exception e) when (e is not OutOfMemoryException) { return new Result(null, e); }
        }, token);
    }

    /// <summary>Never waits. An unsuccessful speculative read gets one fresh attempt at handoff.</summary>
    public ProjectMap? Poll(MapOffer offer)
    {
        Begin(offer, false);
        if (!pending!.IsCompleted) return null;
        var result = pending.GetAwaiter().GetResult();
        bool prefetched = speculative;
        Cancel();
        if (result.Error != null)
        {
            if (prefetched)
            {
                Begin(offer, false);
                return null;
            }
            throw new InvalidDataException(result.Error.Message, result.Error);
        }
        if (prefetched) PrefetchHits++;
        return result.Map;
    }

    public void Cancel()
    {
        pending = null;
        source?.Cancel();
        source?.Dispose();
        source = null;
    }

    public void Dispose()
    {
        disposed = true;
        Cancel();
    }
}
