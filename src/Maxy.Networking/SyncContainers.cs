using System.Collections;

namespace Maxy.Networking;

public sealed class SyncList<T> : SyncCollection<int,T,List<T>>, IReplicatedComponent, IReadOnlyList<T>
{
    public static ulong SchemaId => Schema(1);
    public override int Count => store.Count;
    public T this[int index]
    {
        get => store[index];
        set
        {
            if (!EqualityComparer<T>.Default.Equals(store[index], value))
                Commit(SyncOperation.Replace, index, value);
        }
    }
    public void Add(T item) => Insert(Count, item);
    public void Insert(int index, T item) => Commit(SyncOperation.Insert, index, item);
    public void RemoveAt(int index) => Commit(SyncOperation.Remove, index, default!);
    public bool Remove(T item)
    {
        int index = store.IndexOf(item);
        if (index < 0) return false;
        RemoveAt(index);
        return true;
    }
    public IEnumerator<T> GetEnumerator() => store.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    private protected override List<T> Clone() => new(store);
    private protected override IEnumerable<SyncChange<int,T>> Snapshot() =>
        store.Select((item,index) => new SyncChange<int,T>(SyncOperation.Insert, index, item));
    private protected override bool Apply(List<T> data, SyncChange<int,T> edit)
    {
        int i = edit.Key;
        switch (edit.Operation)
        {
            case SyncOperation.Clear: data.Clear(); return true;
            case SyncOperation.Insert when (uint)i <= data.Count && data.Count < Capacity: data.Insert(i, edit.Value); return true;
            case SyncOperation.Replace when (uint)i < data.Count: data[i] = edit.Value; return true;
            case SyncOperation.Remove when (uint)i < data.Count: data.RemoveAt(i); return true;
            default: return false;
        }
    }
}

public sealed class SyncDictionary<TKey,T> : SyncCollection<TKey,T,Dictionary<TKey,T>>,
    IReplicatedComponent, IReadOnlyDictionary<TKey,T> where TKey : notnull
{
    public static ulong SchemaId => Schema(2);
    public override int Count => store.Count;
    public IEnumerable<TKey> Keys => store.Keys;
    public IEnumerable<T> Values => store.Values;
    public T this[TKey key]
    {
        get => store[key];
        set
        {
            if (!store.TryGetValue(key, out var previous)) Add(key, value);
            else if (!EqualityComparer<T>.Default.Equals(previous, value))
                Commit(SyncOperation.Replace, key, value);
        }
    }
    public void Add(TKey key, T value) => Commit(SyncOperation.Insert, key, value);
    public bool ContainsKey(TKey key) => store.ContainsKey(key);
    public bool TryGetValue(TKey key, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out T value) =>
        store.TryGetValue(key, out value);
    public bool Remove(TKey key)
    {
        if (!ContainsKey(key)) return false;
        Commit(SyncOperation.Remove, key, default!);
        return true;
    }
    public IEnumerator<KeyValuePair<TKey,T>> GetEnumerator() => store.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    private protected override Dictionary<TKey,T> Clone() => new(store);
    private protected override IEnumerable<SyncChange<TKey,T>> Snapshot() =>
        store.Select(x => new SyncChange<TKey,T>(SyncOperation.Insert, x.Key, x.Value));
    private protected override bool Apply(Dictionary<TKey,T> data, SyncChange<TKey,T> edit)
    {
        switch (edit.Operation)
        {
            case SyncOperation.Clear: data.Clear(); return true;
            case SyncOperation.Insert: return data.Count < Capacity && data.TryAdd(edit.Key, edit.Value);
            case SyncOperation.Replace when data.ContainsKey(edit.Key): data[edit.Key] = edit.Value; return true;
            case SyncOperation.Remove: return data.Remove(edit.Key);
            default: return false;
        }
    }
}

public sealed class SyncSet<T> : SyncCollection<T,bool,HashSet<T>>, IReplicatedComponent, IReadOnlyCollection<T>
{
    public static ulong SchemaId => Schema(3);
    public override int Count => store.Count;
    public bool Contains(T item) => store.Contains(item);
    public bool Add(T item)
    {
        if (Contains(item)) return false;
        Commit(SyncOperation.Insert, item, true);
        return true;
    }
    public bool Remove(T item)
    {
        if (!Contains(item)) return false;
        Commit(SyncOperation.Remove, item, false);
        return true;
    }
    public IEnumerator<T> GetEnumerator() => store.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    private protected override HashSet<T> Clone() => new(store);
    private protected override IEnumerable<SyncChange<T,bool>> Snapshot() =>
        store.Select(x => new SyncChange<T,bool>(SyncOperation.Insert, x, true));
    private protected override bool Apply(HashSet<T> data, SyncChange<T,bool> edit)
    {
        switch (edit.Operation)
        {
            case SyncOperation.Clear: data.Clear(); return true;
            case SyncOperation.Insert: return edit.Value && data.Count < Capacity && data.Add(edit.Key);
            case SyncOperation.Remove: return data.Remove(edit.Key);
            default: return false;
        }
    }
}
