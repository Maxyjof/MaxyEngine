using Avalonia.Controls;

namespace Maxy.Editor;

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class CustomEditorAttribute(Type target) : Attribute
{
    public Type Target { get; } = target;
}

[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class CustomPropertyDrawerAttribute(Type target, string field) : Attribute
{
    public Type Target { get; } = target;
    public string Field { get; } = field;
}

[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class MenuItemAttribute(string path) : Attribute
{
    public string Path { get; } = path;
}

[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class ToolbarItemAttribute(string title) : Attribute
{
    public string Title { get; } = title;
}

public sealed record ObjectInfo(Guid Id, string Name, string Kind, Guid? Parent, bool Active,
    IReadOnlyList<string> Components);

/// <summary>UI-thread context. A new context is bound on each editor redraw.</summary>
public abstract class EditorContext
{
    public abstract IReadOnlyList<ObjectInfo> Objects { get; }
    public abstract ObjectInfo? Selection { get; }
    public abstract bool IsPlaying { get; }
    public abstract void Select(Guid id);
    public abstract void FrameSelection();
    public abstract void Log(string message);
    public abstract void ShowWindow<T>() where T : EditorWindow, new();
    public abstract void Repaint();
    public abstract string Read(Guid id, string component, string field);
    public abstract void Set(Guid id, string component, string field, string value);
}

public abstract class EditorGUI
{
    public abstract void Label(string text);
    public abstract void Button(string caption, Action clicked);
    public abstract void Control(Control control);
    /// <summary>Attach the editor's parameter help to a custom Avalonia control.</summary>
    public virtual void SetTooltip(Control control, string title, string explanation, string unit = "")
        => ToolTip.SetTip(control, $"{title} {unit}\n{explanation}");
}

public abstract class Editor
{
    public abstract void OnInspectorGUI(InspectorGUI gui);
}

public abstract class PropertyDrawer
{
    public abstract void OnGUI(InspectorGUI gui, string field);
}

public abstract class InspectorGUI : EditorGUI
{
    public abstract EditorContext Context { get; }
    public abstract string Component { get; }
    public abstract Guid Target { get; }
    public abstract void DrawDefaultInspector();
    public string Read(string field) => Context.Read(Target, Component, field);
    public void Set(string field, string value) => Context.Set(Target, Component, field, value);
    public void Set(string field, float value) => Set(field, value.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
    public abstract void FloatField(string field, string title);
}

public abstract class EditorWindow : IDisposable
{
    public abstract string Title { get; }
    public virtual double Width => 420;
    public virtual double Height => 340;
    public abstract void OnGUI(EditorContext context, EditorGUI gui);
    public virtual void Dispose() { }
}
