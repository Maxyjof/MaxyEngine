using Maxy;

namespace CubeRun;

public abstract class PropScript : Component
{
    public float Angle { get; protected set; }
    public float Lift { get; protected set; }
}
public sealed class Hover : PropScript
{
    float time;
    public override void Update(float dt) { time += dt; Lift = MathF.Sin(time * 3) * .14f; }
}
public sealed class Spin : PropScript
{
    public override void Update(float dt) => Angle += dt * 1.6f;
}

// Discover only code compiled into this project. A scene cannot load external assemblies.
public static class ScriptCatalog
{
    private static readonly Dictionary<string, Type> Known = typeof(PropScript).Assembly.GetTypes()
        .Where(t => t.IsSubclassOf(typeof(PropScript)) && !t.IsAbstract && !t.ContainsGenericParameters &&
                  t.GetConstructor(Type.EmptyTypes) != null)
        .ToDictionary(t => t.Name, StringComparer.Ordinal);
    public static IEnumerable<string> Names => Known.Keys.Order(StringComparer.Ordinal);
    public static bool Contains(string name) => Known.ContainsKey(name);
    public static PropScript Create(string name) => (PropScript)Activator.CreateInstance(Known[name])!;
}
