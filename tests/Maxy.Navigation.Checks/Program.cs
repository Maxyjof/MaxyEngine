using System.Numerics;
using static Maxy.Studio.SceneNavigation;

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

foreach (float aspect in new[] { .45f, 1f, 1.77f, 3f })
{
    var target = new Vector3(1, 2, 3);
    float yaw = .42f, pitch = .63f;
    float radius = EyeDistance(18.6f, aspect);
    var eye = target + Back(yaw, pitch) * radius;
    Look(ref target, ref yaw, ref pitch, radius, 250, -210, 1, false);
    Check(Vector3.Distance(eye, target + Back(yaw, pitch) * radius) < .0001f, "Fly changed camera position");
    Check(yaw < 0 && pitch < 0, "Mouse direction");
    var pivot = target;
    Look(ref target, ref yaw, ref pitch, 0, 330, -10000, 1, true);
    Check(pivot == target && pitch is > 1.5f and < MathF.PI / 2, "Orbit pivot or inverted vertical clamp");
}

Check(Motion(0, 0, 0, 0, 1, 10, false, .1f) == -Vector3.UnitZ, "W");
Check(Motion(0, 0, 1, 0, 0, 10, false, .1f) == Vector3.UnitX, "D");
Check(Motion(.3f, 1.1f, 0, 1, 0, 10, false, .1f) == Vector3.UnitY, "E");
Check(Motion(.3f, 1.1f, 0, -1, 0, 10, false, .1f) == -Vector3.UnitY, "Q");
Check(Motion(0, 0, 0, 0, 0, 10, true, .1f) == Vector3.Zero, "Opposite keys");
Check(MathF.Abs(Motion(.9f, .8f, -1, 0, -1, 10, true, .1f).Length() - 3) < 1e-5f, "Diagonal speed");
Check(Vector3.Distance(Motion(0, .6f, 0, 0, 1, 10, false, .05f) * 2,
    Motion(0, .6f, 0, 0, 1, 10, false, 1)) < .00001f, "Frame rate independence and stall clamp");
Console.WriteLine("PASS fly, orbit, camera aspect, pitch, key directions, boost and frame pacing");
