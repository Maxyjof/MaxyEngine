using LiteNetLib.Utils;

namespace Maxy.Networking;

/// <summary>One revision per observer. Only reliable ordered delivery may advance this cursor on send.</summary>
internal interface ISyncStream
{
    long Revision { get; }
    void WriteSince(NetDataWriter packet, long baseline);

    bool Prepare(NetDataWriter packet, Dictionary<Guid,long> revisions, Guid observer, bool full)
    {
        long baseline = full ? -1 : revisions.GetValueOrDefault(observer, -1);
        if (baseline == Revision) return false;
        WriteSince(packet, baseline);
        revisions[observer] = Revision;
        return true;
    }
}
