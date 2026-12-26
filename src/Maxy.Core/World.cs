namespace Maxy;

/// <summary>Single-threaded world. Components added in a tick start on the next tick.
/// Removals are visible immediately. Teardown runs after the active tick.</summary>
public sealed class World : IDisposable
{
    private readonly Dictionary<Guid, Entity> entities = [];
    private readonly List<Component> components = [];
    private readonly Queue<Component> retired = [];
    private bool dispatching;
    private bool disposed;
    private Entity? host;

    public World() { }

    /// <summary>Receives synchronous component messages through the last OnDestroy.
    /// The sink must not throw, tick or dispose the world.</summary>
    public World(Action<ScriptLog>? logSink) => LogSink = logSink;
    internal Action<ScriptLog>? LogSink { get; private set; }

    public IReadOnlyCollection<Entity> Entities => entities.Values;
    public Entity? Find(Guid id) => entities.GetValueOrDefault(id);

    public Entity CreateEntity(string name) => CreateEntity(name, Guid.NewGuid());

    public Entity CreateEntity(string name, Guid id)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (id == Guid.Empty) throw new ArgumentException("Entity ID must not be empty.", nameof(id));
        var entity = new Entity(this, id, name);
        entities.Add(id, entity);
        return entity;
    }

    /// <summary>World-level scripts share a lazily created host entity.</summary>
    public void Add(Component component)
    {
        ArgumentNullException.ThrowIfNull(component);
        if (component.IsAttached || component.Removed)
            throw new InvalidOperationException("Component instances cannot be reused.");
        if (host is not { IsDestroyed: false }) host = CreateEntity("World");
        host.AddComponent(component);
    }

    /// <summary>Snapshot in registration order, including disabled components.</summary>
    public IReadOnlyList<T> Query<T>() where T : Component
    {
        var matches = new List<T>();
        foreach (var component in components)
            if (!component.Removed && component is T item)
                matches.Add(item);
        return matches;
    }

    internal void Register(Component component) => components.Add(component);
    internal void Unregister(Component component)
    {
        component.Removed = true;
        retired.Enqueue(component);
        if (!dispatching) Drain();
    }

    public void Tick(float deltaSeconds)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!float.IsFinite(deltaSeconds) || deltaSeconds < 0)
            throw new ArgumentOutOfRangeException(nameof(deltaSeconds));
        if (dispatching) throw new InvalidOperationException("Nested ticks are unsupported.");

        dispatching = true;
        try
        {
            int count = components.Count;
            for (int i = 0; i < count; i++)
            {
                var c = components[i];
                if (c.Started || c.Removed || !c.Enabled) continue;
                c.Start();
                c.Started = true;
            }
            for (int i = 0; i < count; i++)
            {
                var c = components[i];
                if (c.Started && !c.Removed && c.Enabled)
                    c.Update(deltaSeconds);
            }
        }
        finally
        {
            dispatching = false;
            Drain();
        }
    }

    /// <summary>Destroy an entire subtree, with child callbacks before their parents.</summary>
    public void Destroy(Entity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        if (entity.World != this) throw new InvalidOperationException("Entity belongs to another world.");
        if (entity.IsDestroyed) return;
        var subtree = new List<Entity> { entity };
        for (int i = 0; i < subtree.Count; i++)
            foreach (var child in subtree[i].Transform.Children)
                subtree.Add(child.Entity);

        bool nested = dispatching;
        dispatching = true;
        try
        {
            for (int i = subtree.Count - 1; i >= 0; i--)
            {
                var current = subtree[i];
                entities.Remove(current.Id);
                current.Retire();
            }
        }
        finally { dispatching = nested; }
        if (!nested) Drain();
    }

    private void Drain()
    {
        if (retired.Count == 0) return;
        List<Exception>? errors = null;
        dispatching = true;
        try
        {
            while (retired.TryDequeue(out var component))
            {
                try { component.Release(); }
                catch (Exception e) { (errors ??= []).Add(e); }
            }
            components.RemoveAll(static c => c.Removed);
        }
        finally { dispatching = false; }
        if (errors != null) throw new AggregateException(errors);
    }

    public void Dispose()
    {
        if (disposed) return;
        if (dispatching) throw new InvalidOperationException("Dispose the world outside callbacks.");
        disposed = true;
        dispatching = true;
        try
        {
            foreach (var root in entities.Values.Where(e => e.Transform.Parent == null).ToArray())
                Destroy(root);
        }
        finally { dispatching = false; }
        host = null;
        try { Drain(); }
        finally { LogSink = null; }
    }
}
