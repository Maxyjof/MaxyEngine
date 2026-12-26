namespace Maxy.Networking;

/// <summary>Optional project hooks. The managed server and each Player have distinct module instances.
/// Register the same schemas on both sides. All callbacks run on the host's simulation thread.</summary>
public interface INetworkGame
{
    void Register(NetworkTypes types);
    void ServerStep(GameServer server) { }
    void ClientStep(GameClient client, bool interact) { }
    string? Status(GameClient client) => null;
}
