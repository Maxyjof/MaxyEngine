namespace Maxy;

/// <summary>One instance belongs to one entity for its lifetime.</summary>
public abstract class Component
{
    private Entity? entity;

    public Entity Entity => entity ?? throw new InvalidOperationException("Component is detached.");
    public Transform Transform => Entity.Transform;
    public World World => Entity.World;
    public bool Enabled { get; set; } = true;
    public bool IsAttached => entity != null && !Removed;
    internal bool Started { get; set; }
    internal bool Removed { get; set; }

    internal void Attach(Entity target)
    {
        if (entity != null || Removed)
            throw new InvalidOperationException("Component instances cannot be reused.");
        entity = target;
    }

    internal void Release()
    {
        try { OnDestroy(); }
        finally { entity = null; }
    }

    public T? GetComponent<T>() where T : Component => Entity.GetComponent<T>();
    public virtual void Start() { }
    public virtual void Update(float deltaSeconds) { }

    /// <summary>Called once on removal, including for disabled or unstarted components.
    /// The owning entity is accessible until the callback returns.</summary>
    public virtual void OnDestroy() { }
}
