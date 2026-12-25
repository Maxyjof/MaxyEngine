namespace Maxy;

/// <summary>A single-threaded simulation with a fixed set of components.</summary>
public sealed class World
{
    private readonly List<Component> components = [];
    private bool started;

    public void Add(Component component)
    {
        ArgumentNullException.ThrowIfNull(component);
        if (started)
            throw new InvalidOperationException("Register components before the first tick.");
        if (component.Owner is not null)
            throw new InvalidOperationException("A component can only be registered once.");

        component.Owner = this;
        components.Add(component);
    }

    public void Tick(float deltaSeconds)
    {
        if (!float.IsFinite(deltaSeconds) || deltaSeconds < 0)
            throw new ArgumentOutOfRangeException(nameof(deltaSeconds));

        if (!started)
        {
            started = true;
            foreach (var component in components)
                component.Start();
        }

        foreach (var component in components)
            component.Update(deltaSeconds);
    }
}
