using System.Numerics;
using Maxy.Networking;

static void Expect(Vector2 actual, Vector2 expected)
{
    if (!(Vector2.Distance(actual, expected) < 1e-5f))
        throw new Exception($"Expected {expected}, got {actual}");
}

Vector2 x = Vector2.UnitX, z = Vector2.UnitY;
Vector2 p = default;
for (int i = 0; i < 60; i++) p = Motor.Step(p, x);
Expect(p, x * 4.5f);
Expect(Motor.Step(default, z * .25f), z * .01875f);
Expect(Motor.Step(default, new(float.MaxValue)), Vector2.Normalize(Vector2.One) * .075f);
Expect(Motor.Step(p, new(float.NaN, 1)), p);
Expect(Motor.Step(p, new(1, float.NegativeInfinity)), p);
Expect(Motor.Step(new(6, 1), x + z), new(6, 1 + .075f / MathF.Sqrt(2)));
Expect(Motor.Step(new(-6, -4.5f), -x - z), new(-6, -4.5f));
Console.WriteLine("PASS fixed speed, analog, diagonal, invalid input, wall sliding and corner");

var client = new Prediction();
client.Reset(new(5.94f, 0));
client.Push(new(1, x));
client.Push(new(2, x));
client.Push(new(2, z));
client.Push(new(3, -x));
Expect(client.Position, new(5.925f, 0));
// The server corrected the first position. Replaying the wall collision gives
// 5.9, unlike adding the raw server error to the current predicted position.
client.Reconcile(1, new(5.9f, 0));
Expect(client.Position, new(5.9f, 0));
client.Reconcile(0, default);
client.Reconcile(3, new(float.NaN));
client.Reconcile(1, new(5.9f, 0));
Expect(client.Position, new(5.9f, 0));
if (client.Corrections != 1) throw new Exception("Incorrect correction count");
Console.WriteLine("PASS authoritative rewind through collision, duplicate input and stale snapshots");

// Delay by 5 steps, send every third step, periodically drop an entire snapshot.
// Server rejects every seventeenth movement. Compare against independent replay.
client.Reset(default);
var path = new Vector2[1501];
var inputs = new Vector2[path.Length];
for (int i = 1; i < path.Length; i++)
{
    inputs[i] = new(MathF.Cos(i * .041f), MathF.Sin(i * .033f));
    path[i] = Motor.Step(path[i - 1], i % 17 == 0 ? default : inputs[i]);
    client.Push(new(i, inputs[i]));
    int ack = i - 5;
    if (ack <= 0 || ack % 3 != 0 || ack % 12 == 0) continue;
    var expected = path[ack];
    for (int j = ack + 1; j <= i; j++) expected = Motor.Step(expected, inputs[j]);
    client.Reconcile(ack, path[ack]);
    Expect(client.Position, expected);
}
client.Reconcile(1500, path[1500]);
Expect(client.Position, path[1500]);
if (client.Corrections == 0) throw new Exception("No correction observed");
Console.WriteLine($"PASS 1500 steps with packet gaps, delayed corrections and final convergence ({client.Corrections} corrections)");

client.Reset(default);
for (int i = 0; i < 300; i++) client.Push(new(i, x));
client.Reconcile(1, -x);
Expect(client.Position, 6 * x);
client.Reconcile(298, z);
Expect(client.Position, z + x * .075f);
client.Reset(default);
client.Push(new(0, -z));
Expect(client.Position, -z * .075f);
if (client.Corrections != 0) throw new Exception("Reset failed");
Console.WriteLine("PASS history overflow recovery and session reset");

var remote = new RemoteMotion();
Expect(remote.Sample(10), default);
remote.Receive(3, x);
remote.Receive(9, 4 * x);
remote.Receive(6, -z);
remote.Receive(9, -z);
remote.Receive(10, new(float.NaN));
Expect(remote.Sample(0), x);
Expect(remote.Sample(7.5f), 3.25f * x);
Expect(remote.Sample(100), 4 * x);
for (int i = 10; i < 120; i++) remote.Receive(i, i * z);
Expect(remote.Sample(0), 88 * z);
Expect(remote.Sample(99.5f), 99.5f * z);
Expect(remote.Sample(120), 119 * z);
Console.WriteLine("PASS remote interpolation, out-of-order packets, hold and ring wrap");
