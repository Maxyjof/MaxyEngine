using System.Numerics;
using Maxy.Runtime;

namespace PhysicsPlayground;

sealed partial class Session
{
    readonly Guid driverNode;
    // Allow exact restoration of the pre-edit contact pose, including Jolt's penetration slop.
    (Cargo Crate, Vector3 Position, Vector3 Velocity)? restorePose;
    readonly Dictionary<Guid, (int Start, int Count)> stackRanges = [];

    public int BodyCount(Guid node) => node == driverNode ? 1 : stackRanges.GetValueOrDefault(node).Count;

    Cargo? ResolveBody(Guid node, int index)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if ((uint)index >= (uint)BodyCount(node)) throw new ArgumentOutOfRangeException(nameof(index));
        return node == driverNode ? null : Crates[stackRanges[node].Start + index];
    }

    public BodySnapshot ReadBody(Guid node, int index)
    {
        var crate = ResolveBody(node, index);
        var body = crate?.Body ?? driver;
        var api = physics.BodyInterface;
        return new(api.GetPosition(body), api.GetRotation(body), crate?.Size / 2 ?? GameModule.DriverHalf,
            api.GetLinearVelocity(body), api.GetAngularVelocity(body), crate != null);
    }

    public void SetBody(Guid node, int index, Vector3 position, Vector3 velocity)
    {
        var crate = ResolveBody(node, index) ?? throw new InvalidOperationException("装卸车由驾驶控制器驱动，仅供观察。");
        var api = physics.BodyInterface;
        var previous = crate.Entity.Transform.Position;
        var oldVelocity = api.GetLinearVelocity(crate.Body);
        bool restoring = restorePose == (crate, position, velocity);
        if (!float.IsFinite(position.LengthSquared()) || (!restoring && position != previous && position.Y > 30))
            throw new InvalidDataException("请输入有效坐标，最高 30 米。");
        if (!float.IsFinite(velocity.LengthSquared()) || (!restoring && velocity != oldVelocity && velocity.LengthSquared() > 900))
            throw new InvalidDataException("线速度大小不能超过 30 m/s。");
        if (position != previous && !restoring)
        {
            var bounds = new GameModule.Bounds(position, crate.Size / 2, crate.Entity.Transform.Rotation);
            // Jolt allows a small contact penetration for resting bodies. Keep horizontal edits
            // possible on the floor, without permitting a move further into the floor.
            if (bounds.OutsideDock(previous))
                throw new InvalidDataException("刚体不能穿过地板或码头边界。");
            if (bounds.Overlaps(new(Vehicle.Transform.Position, GameModule.DriverHalf, Vehicle.Transform.Rotation)))
                throw new InvalidDataException("此位置与装卸车重叠。");
            foreach (var other in Crates)
                if (other != crate && bounds.Overlaps(new(other.Entity.Transform.Position, other.Size / 2, other.Entity.Transform.Rotation)))
                    throw new InvalidDataException("此位置与其他货箱重叠。");
        }
        restorePose = (crate, previous, oldVelocity);
        if (position != previous)
        {
            api.SetPosition(crate.Body, position, JoltPhysicsSharp.Activation.Activate);
            crate.Entity.Transform.Position = position;
        }
        api.SetLinearVelocity(crate.Body, velocity);
    }
}
