using System.Text;
using LiteNetLib;
using LiteNetLib.Utils;

namespace Maxy.Networking;

/// <summary>Only an id and content fingerprint cross the wire. No remote file paths or scripts.</summary>
public readonly record struct MapOffer(string Name, int Revision, Guid Digest)
{
    public static bool ValidName(string name) =>
        name.Length is >= 1 and <= 48 && name.All(c => char.IsLetterOrDigit(c) || c is '-' or '_');
}

public sealed partial class GameServer
{
    public int MapRevision { get; private set; }
    public string? MapName { get; private set; }
    public bool MapReady { get; private set; } = true;
    private Guid mapDigest;

    /// <summary>Call on the server tick thread after loading and validating the local scene.</summary>
    public void ChangeMap(string name, Guid digest)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!MapOffer.ValidName(name) || digest == default) throw new ArgumentException("Invalid map identity.");
        if (!MapReady) throw new InvalidOperationException("A map transition is already pending.");
        MapRevision = checked(MapRevision + 1);
        MapName = name;
        History.Clear();
        mapDigest = digest;
        MapReady = active.Count == 0;
        CoinAvailable = true;
        foreach (var (peer, seat) in active) OfferMap(peer, seat);
    }

    private void OfferMap(NetPeer peer, Seat seat)
    {
        Objects.Forget(seat.Pawn.Entity.Id);
        seat.Loaded = false;
        seat.MapDeadline = Tick + 15 * Motor.TickRate;
        seat.Latest = default;
        seat.Pawn.PickupRequested = false;
        var writer = Protocol.Start(Packet.MapOffer);
        writer.Put(MapRevision);
        writer.Put(mapDigest);
        writer.Put(Encoding.UTF8.GetBytes(MapName!));
        peer.Send(writer, DeliveryMethod.ReliableOrdered);
        Profiler?.Sent(Packet.MapOffer, writer.Length);
    }

    private bool AdvanceMap()
    {
        bool waiting = false;
        foreach (var (peer, seat) in active)
        {
            if (seat.MapDeadline == 0 || seat.Loaded) continue;
            if (Tick >= seat.MapDeadline) peer.Disconnect();
            else waiting = true;
        }
        // Late arrivals never pause an already running round.
        if (!MapReady && waiting) return false;
        MapReady = true;
        foreach (var (peer, seat) in active)
        {
            if (!seat.Loaded || seat.MapDeadline == 0) continue;
            seat.MapDeadline = 0;
            var writer = Protocol.Start(Packet.MapCommit);
            writer.Put(MapRevision);
            peer.Send(writer, DeliveryMethod.ReliableOrdered);
            Profiler?.Sent(Packet.MapCommit, writer.Length);
        }
        return true;
    }
}

public sealed partial class GameClient
{
    public MapOffer? PendingMap { get; private set; }
    public int MapRevision { get; private set; }
    public string? MapName { get; private set; }
    public bool MapReady => PendingMap == null;
    private int acknowledgedMap;

    /// <summary>Call on the client tick thread when the matching local map has finished loading.</summary>
    public void ReadyMap(int revision, Guid localDigest)
    {
        if (peer == null || PendingMap is not { } pending || pending.Revision != revision)
            throw new InvalidOperationException("Stale map revision.");
        if (pending.Digest != localDigest) throw new InvalidDataException("两端的场景文件内容不同。");
        if (acknowledgedMap == revision) return;
        acknowledgedMap = revision;
        var writer = Protocol.Start(Packet.MapReady);
        writer.Put(revision);
        peer.Send(writer, DeliveryMethod.ReliableOrdered);
    }

    private void HandleMap(Packet kind, NetDataReader data)
    {
        if (data.AvailableBytes < 4) return;
        int revision = data.GetInt();
        if (kind == Packet.MapCommit)
        {
            if (data.AvailableBytes != 0 || PendingMap is not { } staged ||
                staged.Revision != revision || acknowledgedMap != revision) return;
            MapRevision = revision;
            MapName = staged.Name;
            PendingMap = null;
            return;
        }
        if (revision <= (PendingMap?.Revision ?? MapRevision) || data.AvailableBytes is < 17 or > 160) return;
        var digest = data.GetGuid();
        var name = Encoding.UTF8.GetString(data.GetRemainingBytes());
        if (digest == default || !MapOffer.ValidName(name)) return;
        PendingMap = new(name, revision, digest);
        ClearMapState();
    }
}
