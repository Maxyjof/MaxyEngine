using Maxy.Networking;
using Maxy.Physics3D;
using System.Numerics;

static class Prediction
{
    static void Check(bool valid, string message)
    {
        if (!valid) throw new Exception(message);
    }

    public static void Run(PhysicsHost host)
    {
        Guid left = Guid.NewGuid(), right = Guid.NewGuid();
        using var server = host.CreateSimulation();
        using var client = host.CreateSimulation();
        foreach (var simulation in new[] { server, client })
        {
            simulation.AddBox(Guid.Empty, new(0, -.5f, 0), Quaternion.Identity, new(10, .5f, 10), false);
            simulation.AddBox(left, new(-.5f, 3, 0), Quaternion.Identity, new(.25f));
            simulation.AddBox(right, new(.5f, 2, 0), Quaternion.Identity, new(.25f));
        }

        var types = new NetworkTypes().AddSceneSync();
        using var room = new GameServer(types: types);
        using var viewer = new GameClient("127.0.0.1", room.Port, latency: 40, types: types);
        var first = room.Objects.Spawn<NetworkRigidbody>();
        var second = room.Objects.Spawn<NetworkRigidbody>();
        first.AlwaysSample = second.AlwaysSample = true;
        first.SceneId = left;
        second.SceneId = right;
        void Publish(NetworkRigidbody channel)
        {
            var p = server.Read(channel.SceneId);
            channel.Capture(server.Tick, p.Position, p.Rotation, Vector3.One, p.Velocity, p.AngularVelocity);
        }
        void Poll()
        {
            room.Step();
            viewer.Step(default);
            Thread.Sleep(3);
        }
        void WaitForSnapshot()
        {
            Publish(first);
            Publish(second);
            for (int i = 0; i < 300; i++)
            {
                Poll();
                if (viewer.Objects.Find<NetworkRigidbody>(first.Entity.Id)?.Tick == server.Tick &&
                    viewer.Objects.Find<NetworkRigidbody>(second.Entity.Id)?.Tick == server.Tick) return;
            }
            throw new Exception("No complete Jolt snapshot");
        }
        RigidState Decode(NetworkRigidbody channel)
        {
            var p = viewer.Objects.Find<NetworkRigidbody>(channel.Entity.Id)!;
            return new(p.SceneId, p.Position, p.Rotation, p.Velocity, p.AngularVelocity);
        }

        // Local prediction includes an unconfirmed shove and a spin. Both must be undone.
        client.Step([new(left, new(4, 0, 0), new(0, 0, 6))]);
        server.Step();
        while (server.Tick < 12)
        {
            server.Step();
            client.Step();
        }
        WaitForSnapshot();
        var delayed = new[] { Decode(first), Decode(second) };
        Check(Vector3.Distance(client.Read(left).Position, server.Read(left).Position) > .5f, "No predicted divergence");
        while (server.Tick < 30)
        {
            RigidInput[] inputs = server.Tick == 20 ? [new(right, new(0, .6f, 0), new(0, 1, 0))] : [];
            client.Step(inputs);
            server.Step(inputs);
        }

        Check(client.Reconcile(12, delayed) == ReconcileResult.Replayed && client.LastReplaySteps == 18,
            "Prediction input replay failed");
        foreach (var id in new[] { left, right })
        {
            var a = server.Read(id);
            var b = client.Read(id);
            Check(Vector3.Distance(a.Position, b.Position) < .001f &&
                Vector3.Distance(a.Velocity, b.Velocity) < .001f &&
                MathF.Abs(Quaternion.Dot(a.Rotation, b.Rotation)) > .9999f &&
                Vector3.Distance(a.AngularVelocity, b.AngularVelocity) < .001f, "Body replay diverged");
        }
        Check(client.Read(right).AngularVelocity.Y > .9f, "Angular input not integrated");
        Console.WriteLine("PASS Jolt UDP snapshot for two bodies, 18 replay steps, angular and linear correction");

        var saved = client.Read(left);
        void Reject(params RigidState[] states)
        {
            try { client.Reconcile(30, states); }
            catch (ArgumentException) { return; }
            throw new Exception("Invalid snapshot accepted");
        }
        Reject(delayed[0]);
        Reject(delayed[0], delayed[0]);
        Reject(delayed[0], delayed[1] with { Rotation = default });
        Reject(delayed[0], delayed[1] with { Velocity = new(float.NaN) });
        Check(client.Read(left) == saved && client.Reconcile(12, delayed) == ReconcileResult.Stale, "Frame not atomic");

        while (server.Tick < 120)
        {
            server.Step();
            client.Step();
        }
        WaitForSnapshot();
        Check(server.Read(left).Position.Y is > .21f and < .27f, "Fell through ground");
        Check(client.Reconcile(120, [Decode(first), Decode(second)]) == ReconcileResult.Restored,
            "Same-tick reconcile failed");
        Check(Vector3.Distance(client.Read(left).Position, server.Read(left).Position) < .001f,
            "Resting contact position diverged");
        Console.WriteLine("PASS Jolt ground contact, atomic invalid frame rejection and stale protection");

        for (int i = 0; i < 3; i++) server.Step();
        for (int i = 0; i < RigidSimulation.HistoryLength + 4; i++) client.Step();
        Check(client.Reconcile(server.Tick, [server.Read(left), server.Read(right)]) == ReconcileResult.Reset &&
            client.Tick == server.Tick, "Expired input history");
        server.Step();
        Check(client.Reconcile(server.Tick, [server.Read(left), server.Read(right)]) == ReconcileResult.Reset &&
            client.Tick == server.Tick, "Leading server");
        Console.WriteLine("PASS Jolt history overflow and leading-server reset");
    }
}
