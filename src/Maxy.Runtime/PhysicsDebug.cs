using System.Numerics;

namespace Maxy.Runtime;

/// <summary>World-space box pose. Velocities are measured in metres and radians per second.</summary>
public readonly record struct BodySnapshot(Vector3 Position, Quaternion Rotation, Vector3 HalfExtents,
    Vector3 Velocity, Vector3 AngularVelocity, bool CanEdit);

/// <summary>Optional debugger for a running session. Indices must stay stable within each node.
/// Called on the simulation thread. SetBody runs between ticks and must validate before writing.</summary>
public interface IPhysicsDebug
{
    int BodyCount(Guid node);
    BodySnapshot ReadBody(Guid node, int index);
    void SetBody(Guid node, int index, Vector3 position, Vector3 velocity);
}
