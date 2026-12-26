using LiteNetLib;
using LiteNetLib.Utils;

namespace Maxy.Networking;

public sealed partial class GameServer
{
    /// <summary>Transport hook for generated client RPCs. Only currently visible replicas receive
    /// events. Returns the number of peers queued, not a delivery acknowledgement.</summary>
    public int SendClientRpc(Component component, Guid? target, bool excludeOwner, Action<NetDataWriter> encode)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!component.IsAttached || target == Guid.Empty) return 0;
        var id = component.Entity.Id;
        var owner = Objects.OwnerOf(id);
        NetDataWriter? writer = null;
        int sent = 0;
        foreach (var (peer, seat) in active)
        {
            if (seat.MapDeadline != 0) continue;
            var viewer = seat.Pawn.Entity.Id;
            if (target.HasValue && viewer != target.Value || excludeOwner && viewer == owner ||
                !Objects.Observes(viewer, component)) continue;
            if (writer == null)
            {
                writer = Protocol.Start(Packet.Rpc);
                writer.Put(id);
                encode(writer);
            }
            peer.Send(writer, DeliveryMethod.ReliableOrdered);
            Objects.Profiler?.Sent(Packet.Rpc, writer.Length, id, component.GetType().Name);
            sent++;
        }
        return sent;
    }
}
