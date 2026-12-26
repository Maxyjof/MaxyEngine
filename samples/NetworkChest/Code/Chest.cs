using System.Numerics;
using Maxy.Networking;

namespace Sandbox;

public sealed partial class GameModule
{
    private NetworkPrefab? chest;
    private int spawnTick;

    // Call from INetworkGame.ServerStep. This hook never runs on a remote client.
    private void UpdateChest(GameServer server)
    {
        if (server.Players.Count == 0) return;
        if (chest is { IsAttached: false }) chest = null;
        if (chest == null)
        {
            if (server.Tick < spawnTick) return;
            chest = server.SpawnPrefab("Chest", new Vector3(0, .2f, 1.1f), visibilityRange: 8);
            spawnTick = server.Tick;
        }

        float seconds = (server.Tick - spawnTick) / (float)Motor.TickRate;
        if (seconds >= 8)
        {
            server.DespawnPrefab(chest.Entity.Id);
            chest = null;
            spawnTick = server.Tick + 2 * Motor.TickRate;
            return;
        }

        var position = new Vector3(0, .2f + .15f * MathF.Sin(seconds * 2), 1.1f);
        chest.Capture(server.Tick, position, Quaternion.CreateFromAxisAngle(Vector3.UnitY, seconds), chest.Scale);
    }
}
