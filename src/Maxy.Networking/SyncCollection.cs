using LiteNetLib.Utils;
using System.Text;

namespace Maxy.Networking;

public enum SyncOperation : byte { Reset, Insert, Replace, Remove, Clear }
public enum SyncResult { Applied, Stale, NeedSnapshot, Invalid }
public readonly record struct SyncChange<TKey, TValue>(SyncOperation Operation, TKey Key, TValue Value);

/// <summary>Small authoritative collections. A fresh component accepts a full frame before any delta.
/// Client mutations are disabled as soon as the first frame has been accepted.</summary>
public abstract class SyncCollection<TKey, TValue, TStore> : Component, ISyncStream where TStore : new()
{
    public const int Capacity = 256;
    private const int History = 128;
    private readonly Queue<SyncChange<TKey,TValue>> history = new();
    private protected TStore store = new();
    private bool replica;
    private protected SyncCollection() { }
    public long Revision { get; private set; }
    public abstract int Count { get; }
    public event Action<SyncChange<TKey,TValue>>? Changed;

    private protected static ulong Schema(byte kind) =>
        0x4D41585943000000UL | (ulong)kind << 16 | (ulong)Scalar<TKey>.Tag << 8 | Scalar<TValue>.Tag;

    private protected abstract TStore Clone();
    private protected abstract IEnumerable<SyncChange<TKey,TValue>> Snapshot();
    private protected abstract bool Apply(TStore destination, SyncChange<TKey,TValue> edit);

    private protected void Commit(SyncOperation operation, TKey key, TValue value)
    {
        if (replica) throw new InvalidOperationException("Only the server can mutate a replicated collection.");
        if (operation != SyncOperation.Clear) Scalar<TKey>.Validate(key);
        if (operation is SyncOperation.Insert or SyncOperation.Replace) Scalar<TValue>.Validate(value);
        var edit = new SyncChange<TKey,TValue>(operation, key, value);
        if (!Apply(store, edit)) throw new InvalidOperationException("Invalid collection operation or capacity exceeded.");
        if (history.Count == History) history.Dequeue();
        history.Enqueue(edit);
        Revision++;
        Changed?.Invoke(edit);
    }

    public void Clear()
    {
        if (Count > 0) Commit(SyncOperation.Clear, default!, default!);
    }

    public void WriteSince(NetDataWriter packet, long baseline)
    {
        if (replica) throw new InvalidOperationException("Replicas cannot publish snapshots.");
        if (baseline < Revision - history.Count || baseline > Revision) baseline = -1;
        bool full = baseline == -1;
        int count = full ? Count : (int)(Revision - baseline);
        packet.Put(baseline);
        packet.Put(Revision);
        packet.Put((ushort)count);
        foreach (var edit in full ? Snapshot() : history.Skip(history.Count - count))
        {
            packet.Put((byte)edit.Operation);
            if (edit.Operation != SyncOperation.Clear) Scalar<TKey>.Write(packet, edit.Key);
            if (edit.Operation is SyncOperation.Insert or SyncOperation.Replace) Scalar<TValue>.Write(packet, edit.Value);
        }
    }

    public SyncResult ReadFrame(NetDataReader packet)
    {
        if (!packet.TryGetLong(out long baseline) || !packet.TryGetLong(out long target) ||
            !packet.TryGetUShort(out ushort count) || baseline < -1 || target < 0 || count > Capacity)
            return SyncResult.Invalid;
        bool full = baseline < 0;
        if (full ? target < count : target - baseline != count || count > History) return SyncResult.Invalid;
        if (replica && target <= Revision) return SyncResult.Stale;
        if (!replica && Revision != 0) return SyncResult.Invalid;
        if (!full && (!replica || baseline != Revision)) return SyncResult.NeedSnapshot;

        // Decode into staging storage. A truncated or contradictory edit must never partially apply.
        TStore staged = full ? new() : Clone();
        var notifications = full ? null : new SyncChange<TKey,TValue>[count];
        for (int i = 0; i < count; ++i)
        {
            if (!packet.TryGetByte(out byte code)) return SyncResult.Invalid;
            var op = (SyncOperation)code;
            if (full && op != SyncOperation.Insert) return SyncResult.Invalid;
            TKey key = default!;
            TValue value = default!;
            if (op != SyncOperation.Clear && !Scalar<TKey>.Read(packet, out key)) return SyncResult.Invalid;
            if (op is SyncOperation.Insert or SyncOperation.Replace && !Scalar<TValue>.Read(packet, out value))
                return SyncResult.Invalid;
            var edit = new SyncChange<TKey,TValue>(op, key, value);
            if (!Apply(staged, edit)) return SyncResult.Invalid;
            if (!full) notifications![i] = edit;
        }
        if (packet.AvailableBytes != 0) return SyncResult.Invalid;
        store = staged;
        Revision = target;
        replica = true;
        if (full) Changed?.Invoke(new(SyncOperation.Reset, default!, default!));
        else foreach (var edit in notifications!) Changed?.Invoke(edit);
        return SyncResult.Applied;
    }

    public void WriteSnapshot(NetDataWriter writer, bool isOwner) => WriteSince(writer, -1);
    public bool TryReadSnapshot(NetDataReader reader, bool isOwner) =>
        ReadFrame(reader) is SyncResult.Applied or SyncResult.Stale;
    public bool TryInvokeServerRpc(NetDataReader reader, bool isOwner) => false;
    public bool TryInvokeClientRpc(NetDataReader reader) => false;
}

internal static class Scalar<T>
{
    private const int MaxBytes = 96;
    private static readonly UTF8Encoding Utf8 = new(false, true);

    internal static byte Tag =>
        typeof(T) == typeof(int) ? (byte)1 : typeof(T) == typeof(long) ? (byte)2 :
        typeof(T) == typeof(byte) ? (byte)3 : typeof(T) == typeof(bool) ? (byte)4 :
        typeof(T) == typeof(float) ? (byte)5 : typeof(T) == typeof(Guid) ? (byte)6 :
        typeof(T) == typeof(string) ? (byte)7 : typeof(T) == typeof(uint) ? (byte)8 :
        typeof(T) == typeof(ulong) ? (byte)9 : throw new NotSupportedException($"Unsupported collection type {typeof(T)}");

    internal static void Validate(T value)
    {
        _ = Tag;
        if (value is null || value is float f && !float.IsFinite(f) ||
            value is string s && Utf8.GetByteCount(s) > MaxBytes)
            throw new ArgumentException("Invalid scalar or UTF-8 text longer than 96 bytes.", nameof(value));
    }

    internal static void Write(NetDataWriter writer, T value)
    {
        switch (value)
        {
            case int i: writer.Put(i); break;
            case long l: writer.Put(l); break;
            case byte b: writer.Put(b); break;
            case bool b: writer.Put(b); break;
            case float f: writer.Put(f); break;
            case Guid g: writer.Put(g); break;
            case string s:
                var bytes = Utf8.GetBytes(s);
                writer.Put((byte)bytes.Length);
                writer.Put(bytes);
                break;
            case uint u: writer.Put(u); break;
            case ulong u: writer.Put(u); break;
            default: throw new NotSupportedException();
        }
    }

    internal static bool Read(NetDataReader reader, out T result)
    {
        result = default!;
        object value;
        switch (Tag)
        {
            case 1 when reader.TryGetInt(out int i): value = i; break;
            case 2 when reader.TryGetLong(out long l): value = l; break;
            case 3 when reader.TryGetByte(out byte b): value = b; break;
            case 4 when reader.TryGetByte(out byte bit) && bit <= 1: value = bit == 1; break;
            case 5 when reader.TryGetFloat(out float f) && float.IsFinite(f): value = f; break;
            case 6 when reader.AvailableBytes >= 16: value = reader.GetGuid(); break;
            case 7 when reader.TryGetByte(out byte n) && n <= MaxBytes && reader.AvailableBytes >= n:
                var bytes = new byte[n];
                reader.GetBytes(bytes, n);
                try { value = Utf8.GetString(bytes); }
                catch (DecoderFallbackException) { return false; }
                break;
            case 8 when reader.TryGetUInt(out uint u): value = u; break;
            case 9 when reader.TryGetULong(out ulong ul): value = ul; break;
            default: return false;
        }
        result = (T)value;
        return true;
    }
}
