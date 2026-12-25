using System.Numerics;
using Maxy;

static void Check(bool condition, string description)
{
    if (!condition) throw new Exception(description);
}

static void Throws<T>(Action action) where T : Exception
{
    try { action(); }
    catch (T) { return; }
    throw new Exception($"Expected {typeof(T).Name}");
}

using (var a = new World())
using (var b = new World())
{
    var id = Guid.NewGuid();
    var root = a.CreateEntity("Root", id);
    var other = b.CreateEntity("Root", id);
    Check(a.Find(id) == root && b.Find(id) == other, "World isolation");
    Throws<ArgumentException>(() => a.CreateEntity("Repeat", id));
    Throws<ArgumentException>(() => a.CreateEntity("Empty", Guid.Empty));
    Throws<ArgumentException>(() => root.Name = " ");
    Throws<ArgumentOutOfRangeException>(() => root.Transform.Position = new(float.NaN));
    Throws<ArgumentOutOfRangeException>(() => root.Transform.Rotation = default);
    Throws<ArgumentOutOfRangeException>(() => a.Tick(-1));
    Throws<ArgumentOutOfRangeException>(() => a.Tick(float.PositiveInfinity));

    var child = a.CreateEntity("Child");
    var leaf = a.CreateEntity("Leaf");
    root.Transform.Position = new(10, 0, 0);
    root.Transform.Scale = new(2, 3, 4);
    root.Transform.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2);
    child.Transform.Position = Vector3.UnitX;
    child.Transform.Parent = root.Transform;
    leaf.Transform.Position = Vector3.UnitY;
    leaf.Transform.Parent = child.Transform;
    Check(Vector3.Distance(leaf.Transform.WorldPosition, new(10, 3, -2)) < .0001f, "Hierarchical TRS");
    Throws<InvalidOperationException>(() => root.Transform.Parent = leaf.Transform);
    Throws<InvalidOperationException>(() => child.Transform.Parent = child.Transform);
    Throws<InvalidOperationException>(() => child.Transform.Parent = other.Transform);
    Throws<InvalidOperationException>(() => a.Destroy(other));
    Check(root.Transform.Children.Single() == child.Transform, "Rejected changes must be atomic");
    child.Transform.Parent = null;
    Check(leaf.Transform.WorldPosition == new Vector3(1, 1, 0), "Local reparent");
    child.Transform.Parent = root.Transform;

    var log = new List<string>();
    foreach (var entity in new[] { root, child, leaf })
        entity.AddComponent(new Probe { Destroying = self => log.Add(self.Entity.Name) });
    root.Destroy();
    root.Destroy();
    Check(a.Entities.Count == 0 && b.Entities.Count == 1, "Recursive destruction");
    Check(log.SequenceEqual(["Leaf", "Child", "Root"]), "Child-first teardown");
    Throws<ObjectDisposedException>(() => child.AddComponent<Probe>());
    Throws<ObjectDisposedException>(() => other.Transform.Parent = root.Transform);
    Console.WriteLine("PASS identity, isolation, parent transforms, cycle protection, cascade disposal");
}

using (var world = new World())
{
    var entity = world.CreateEntity("Mover");
    var events = new List<string>();
    var mover = entity.AddComponent(new Probe { Starting = _ => events.Add("start A") });
    var target = entity.AddComponent(new Probe
    {
        Starting = _ => events.Add("start B"),
        Updating = _ => events.Add("update B"),
        Destroying = _ => events.Add("destroy B")
    });
    mover.Updating = self =>
    {
        events.Add("update A");
        Check(entity.RemoveComponent(target), "Remove sibling");
        Check(!entity.RemoveComponent(target), "Repeated removal");
        self.Entity.AddComponent(new Probe
        {
            Starting = _ => events.Add("start C"),
            Updating = _ => events.Add("update C")
        });
        Throws<InvalidOperationException>(() => world.Tick(1));
        self.Enabled = false;
    };
    Check(entity.GetComponent<Probe>() == mover && mover.GetComponent<Probe>() == mover, "Registration order");
    Throws<InvalidOperationException>(() => world.Add(mover));
    world.Tick(0);
    Check(events.SequenceEqual(["start A", "start B", "update A", "destroy B"]), "Mid-tick changes");
    Check(world.Query<Probe>().Count == 2 && !target.IsAttached, "Live queries");
    Throws<InvalidOperationException>(() => entity.AddComponent(target));
    events.Clear();
    world.Tick(.1f);
    world.Tick(.1f);
    Check(events.SequenceEqual(["start C", "update C", "update C"]), "Delayed startup");
    Check(entity.RemoveComponent<Probe>() && !mover.IsAttached, "Remove by type");
    Console.WriteLine("PASS start/update order, dynamic add/remove, query, disabled callbacks");
}

var legacy = new World();
int steps = 0;
var hidden = new Probe { Enabled = false, Starting = _ => steps++, Updating = _ => steps += 2 };
legacy.Add(hidden);
legacy.Tick(0);
Check(steps == 0, "Disabled startup");
hidden.Enabled = true;
legacy.Tick(0);
Check(steps == 3, "Legacy World.Add");
legacy.Add(new Probe { Destroying = _ => throw new InvalidOperationException("test") });
Throws<AggregateException>(legacy.Dispose);
legacy.Dispose();
Check(!hidden.IsAttached && legacy.Entities.Count == 0, "Cleanup after callback failure");
Throws<ObjectDisposedException>(() => legacy.Tick(0));
Console.WriteLine("PASS legacy scripts, idempotent disposal, teardown exception safety");

sealed class Probe : Component
{
    public Action<Probe>? Starting, Updating, Destroying;
    public override void Start() => Starting?.Invoke(this);
    public override void Update(float dt) => Updating?.Invoke(this);
    public override void OnDestroy() => Destroying?.Invoke(this);
}
