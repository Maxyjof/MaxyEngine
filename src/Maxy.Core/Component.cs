using System.Runtime.CompilerServices;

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

    /// <summary>Send an informational message to this world's optional log sink.</summary>
    protected void Log(string message, [CallerFilePath] string file = "", [CallerLineNumber] int line = 0,
        [CallerMemberName] string member = "") => Write(ScriptLogLevel.Info, message, null, file, line, member);

    protected void LogWarning(string message, [CallerFilePath] string file = "", [CallerLineNumber] int line = 0,
        [CallerMemberName] string member = "") => Write(ScriptLogLevel.Warning, message, null, file, line, member);

    protected void LogError(string message, [CallerFilePath] string file = "", [CallerLineNumber] int line = 0,
        [CallerMemberName] string member = "") => Write(ScriptLogLevel.Error, message, null, file, line, member);

    /// <summary>Report a caught exception with its full text. Does not throw or pause playback itself.</summary>
    protected void LogException(Exception exception, [CallerFilePath] string file = "", [CallerLineNumber] int line = 0,
        [CallerMemberName] string member = "")
    {
        ArgumentNullException.ThrowIfNull(exception);
        Write(ScriptLogLevel.Error, exception.Message, exception, file, line, member);
    }

    private void Write(ScriptLogLevel level, string message, Exception? exception, string file, int line, string member)
    {
        // Detached inspector prototypes are silent. OnDestroy still owns its entity during Release.
        if (entity is not { } owner || owner.World.LogSink is not { } sink) return;
        sink(new(level, message ?? "", exception?.ToString() ?? "", owner.Id, owner.Name,
            GetType().Name, file ?? "", line, member ?? ""));
    }

    public virtual void Start() { }
    public virtual void Update(float deltaSeconds) { }

    /// <summary>Called once on removal, including for disabled or unstarted components.
    /// The owning entity is accessible until the callback returns.</summary>
    public virtual void OnDestroy() { }
}
