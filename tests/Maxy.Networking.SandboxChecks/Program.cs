using Maxy.Networking;
using Maxy.Runtime;
using Maxy.Server;
using Sandbox;

using var module = new GameModule();
var types = new NetworkTypes().AddSceneSync();
using var server = new GameServer(types: types);
using var host = new NetworkSceneHost(module, server);
using var client = new GameClient("127.0.0.1", server.Port, types: types);
var display = new NetworkScene();
var parent = new Node("Root", "Cube", X: 1);
var ring = new Node("Ring", "Torus", Y: 1)
{
    Network = new(SyncAnimator: true, OwnerNumber: 1), Parent = parent.Id,
    Components = new() { ["Bob"] = new() }
};
var cube = new Node("Drop", "Cube", Y: 3, X: -2) { Network = new(SyncRigidbody: true) };
var hidden = new Node("Outside", "Cube", X: 20) { Network = new(VisibilityRange: 2) };
var map = new Document([parent, ring, cube, hidden]);
module.Validate(map);
var before = module.Build(map, null, 0, false).Count;
Document output = map;
void Run(int ticks)
{
    for (int i = 0; i < ticks; i++)
    {
        server.Step();
        host.Step(server, map);
        client.Step(default);
        display.Update(map, client.Objects, out output);
        Thread.Sleep(3);
    }
}

Run(125);
Check(client.Connected && display.PoseCount == 2 && display.AnimatorCount == 1, "three observed scene channels");
var rendered = output.Items[1];
Check(Math.Abs(rendered.Y - ring.Y) > .025 && rendered.Yaw > 10 && output.Matrix(rendered).Translation.X == 1,
    "server Bob behaviour, parented transform and animation playback");
Check(output.Items[2].Y is > -.05f and < .05f && cube.Y == 3, $"Jolt pivot restored to floor at {output.Items[2].Y}");
Check(output.Items[3].Inactive && module.Build(output, null, 0, false).Count < before, "out-of-range replica hidden in actual mesh");
var owned = client.Objects.Entities.Where(e => e.GetComponent<SceneReplica>()?.SceneId == ring.Id).ToArray();
Check(owned.Length == 2 && owned.All(e => client.Objects.OwnerOf(e.Id) == client.Owner), "both channels assigned to seat 1");

map = new Document([parent]);
Run(45);
Check(client.Objects.Entities.Count == 0 && output.Items.Length == 1, "map switch retired old channels");
static void Check(bool ok, string message)
{
    if (!ok) throw new InvalidOperationException(message);
    Console.WriteLine("PASS " + message);
}
