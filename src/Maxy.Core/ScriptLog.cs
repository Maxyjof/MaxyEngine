namespace Maxy;

public enum ScriptLogLevel { Info, Warning, Error }

/// <summary>Value snapshot. Keeping a log entry does not keep a script assembly,
/// its exception objects, the component or its World alive.</summary>
public readonly record struct ScriptLog(ScriptLogLevel Level, string Message, string Detail,
    Guid EntityId, string EntityName, string Component, string File, int Line, string Member);
