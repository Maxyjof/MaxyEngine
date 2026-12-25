namespace Maxy;

public sealed class Entity
{
    private readonly List<Component> components = [];
    private string name;

    internal Entity(World world, Guid id, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        World = world;
        Id = id;
        this.name = name;
        Transform = new Transform(this);
        Components = components.AsReadOnly();
    }

    public World World { get; }
    public Guid Id { get; }
    public Transform Transform { get; }
    public IReadOnlyList<Component> Components { get; }
    public bool IsDestroyed { get; internal set; }
    public string Name
    {
        get => name;
        set
        {
            CheckAlive();
            ArgumentException.ThrowIfNullOrWhiteSpace(value);
            name = value;
        }
    }

    internal void CheckAlive() => ObjectDisposedException.ThrowIf(IsDestroyed, this);

    public T AddComponent<T>() where T : Component, new() => AddComponent(new T());

    public T AddComponent<T>(T instance) where T : Component
    {
        CheckAlive();
        ArgumentNullException.ThrowIfNull(instance);
        instance.Attach(this);
        components.Add(instance);
        World.Register(instance);
        return instance;
    }

    public T? GetComponent<T>() where T : Component
    {
        foreach (var component in components)
            if (component is T match)
                return match;
        return null;
    }

    public bool RemoveComponent<T>() where T : Component
        => GetComponent<T>() is { } found && RemoveComponent(found);

    public bool RemoveComponent(Component instance)
    {
        CheckAlive();
        ArgumentNullException.ThrowIfNull(instance);
        if (!instance.IsAttached || instance.Entity != this) return false;
        components.RemoveAt(components.FindIndex(c => ReferenceEquals(c, instance)));
        World.Unregister(instance);
        return true;
    }

    public void Destroy() => World.Destroy(this);

    internal void Retire()
    {
        IsDestroyed = true;
        Transform.Detach();
        for (int i = components.Count - 1; i >= 0; i--)
            World.Unregister(components[i]);
        components.Clear();
    }
}
