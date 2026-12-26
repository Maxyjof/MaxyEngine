using System.Diagnostics;
using System.Numerics;
using Maxy.Networking;
using Maxy.Rendering;
using Maxy.Runtime;

namespace Maxy.Player;

// The module supplies the visual template and optional network gameplay hooks.
// The server owns motion, player identities, pickup arbitration and scores.
sealed class NetworkSession : IPlaySession
{
    private readonly GameClient client;
    private Document scene;
    private readonly GameProject project;
    private readonly MapLoader maps;
    private string? mapError;
    private Document? stagedScene;
    private int stagedRevision;
    private readonly INetworkGame? hooks;
    private readonly Process? parent;
    private readonly Vertex[] visitor, coin;
    private readonly NetworkScene replicas;
    private Vertex[] backdrop = [];
    private ObjectMotion[] backdropMotion = [];
    private readonly MotionMesh frame;
    private readonly Stopwatch connection = Stopwatch.StartNew();
    private static readonly Vector3[] Palette =
    [
        new(.08f,.56f,1), new(1,.18f,.16f), new(.16f,.82f,.38f), new(.66f,.24f,.96f),
        new(.97f,.40f,.08f), new(.05f,.76f,.77f), new(.93f,.19f,.56f), new(.53f,.62f,.02f)
    ];
    private bool pickup, notified;
    private int peakPlayers, peakPrefabs, pickupAttempts, testTicks;
    private float nextReconnect;
    internal Document? DisplayScene { get; private set; }
    internal string? MapName => client.MapName;
    public NetworkOptions Options { get; }
    public IReadOnlyList<PlayerView> Players => client.Players;
    public bool Attached => client.Connected && client.Owner != Guid.Empty && Players.Any(p => p.Id == client.Owner);
    public bool ReadyToVerify => Attached && peakPlayers >= Options.Expected;
    public bool IsOwner(Guid id) => id == client.Owner;
    public bool VerificationComplete => testTicks >= 100 + 2 * Options.Latency * Motor.TickRate / 1000;
    public bool ParentExited => parent?.HasExited == true;
    public string? Result => null;

    public NetworkSession(GameProject project, NetworkOptions options)
    {
        if (project.ModuleName != "Sandbox" || project.Module is not ISceneGeometry module)
            throw new NotSupportedException("联机试玩需要 Sandbox 模板中的访客与圆柱。");
        Options = options;
        var template = project.Scene.Items.FirstOrDefault(n => n.Kind == "Visitor") ?? new Node("访客", "Visitor");
        var model = template with { Parent = null, X = 0, Y = 0, Z = 0, Inactive = false };
        visitor = module.WorldVertices(new Document([model]), null, 0, 0);
        coin = module.WorldVertices(new Document([new Node("金币", "Cylinder", Y:.07f, Scale:.6f, ScaleY:.13f)]), null, 0, 0);
        // Deactivate the original avatars and their children without changing the project.
        this.project = project;
        maps = new(project.Root);
        scene = EnvironmentScene(project.Scene);
        frame = new MotionMesh(4 * visitor.Length + coin.Length);
        if (options.ParentPid != 0) parent = Process.GetProcessById(options.ParentPid);
        hooks = project.Module as INetworkGame;
        var types = new NetworkTypes();
        hooks?.Register(types);
        replicas = project.Module.SupportsNetworkObjects
            ? new NetworkScene(NetworkPrefabLibrary.Load(project.Root, project.Module, types.AddSceneSync()))
            : new NetworkScene();
        client = new GameClient(options.Host, options.Port, options.Room, options.Latency, options.Loss, types);
    }

    static Document EnvironmentScene(Document source) =>
        new(source.Items.Select(n => n.Kind == "Visitor" ? n with { Inactive = true } : n).ToArray());

    void UpdateMap()
    {
        if (client.Owner == Guid.Empty)
        {
            maps.Cancel();
            stagedRevision = 0;
            stagedScene = null;
            return;
        }
        if (client.PendingMap is { } map && stagedRevision != map.Revision)
        {
            try
            {
                if (maps.Poll(map) is not { } local) return;
                // User-supplied module methods run on the owner thread only.
                local.Scene.ValidateFields(project.Module);
                project.Module.Validate(local.Scene);
                stagedScene = EnvironmentScene(local.Scene);
                client.ReadyMap(map.Revision, local.Digest);
                stagedRevision = map.Revision;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                mapError = $"无法加载地图 {map.Name} · {ex.Message}";
                client.Disconnect();
                return;
            }
        }
        if (client.MapReady && stagedScene != null && client.MapRevision == stagedRevision)
        {
            scene = stagedScene;
            stagedScene = null;
        }
        if (client.UpcomingMap is { } next) maps.Prefetch(next);
    }

    public string Hud
    {
        get
        {
            var local = Players.FirstOrDefault(p => IsOwner(p.Id));
            string who = Attached ? $"P{local.Number}  ·  {local.Score} 分" : "等待加入";
            var status = Attached ? hooks?.Status(client) : null;
            var mapLabel = client.MapName is { } name ? $" · {name}" : "";
            return $"{Options.Room}{mapLabel}    /    {who}    /    {Players.Count} 人{(string.IsNullOrEmpty(status) ? "" : "    ·    " + status)}\n" +
                $"{client.Ping} ms   ·   ↑ {client.SentBytes/1024d:0.0} KB   ↓ {client.ReceivedBytes/1024d:0.0} KB   ·   校正 {client.Corrections}";
        }
    }
    public string Hint => "WASD 移动    E 拾取    R 重连    Esc 退出";
    public string? ConnectionMessage => mapError ?? (client.PendingMap is { } pending ? $"正在同步地图 {pending.Name}…" : Attached ? null : client.Connected ? "正在同步玩家…" :
        connection.Elapsed.TotalSeconds < 4 ? "正在连接房间…" : "未连接    /    R 重试");

    public void Reconnect()
    {
        if (connection.Elapsed.TotalSeconds < nextReconnect) return;
        stagedRevision = 0;
        stagedScene = null;
        mapError = null;
        maps.Cancel();
        client.Reconnect();
        connection.Restart();
        nextReconnect = 1;
        pickup = false;
    }

    public void Pickup() => pickup = Attached;

    public void Step(Vector2 input)
    {
        if (pickup) pickupAttempts++;
        client.Step(input, pickup);
        UpdateMap();
        if (client.Connected) hooks?.ClientStep(client, pickup);
        pickup = false;
        peakPlayers = Math.Max(peakPlayers, Players.Count);
    }

    public void NotifyReady()
    {
        if (notified || !Attached || Options.Ready == null) return;
        var target = Path.GetFullPath(Options.Ready);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        string temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, client.Owner.ToString());
            File.Move(temp, target);
        }
        finally { File.Delete(temp); }
        notified = true;
    }

    public Vector2 VerificationInput()
    {
        if (!ReadyToVerify) return default;
        var me = Players.First(p => IsOwner(p.Id));
        testTicks++;
        if (testTicks <= 8) return default;
        if (testTicks > 50 || !client.CoinAvailable)
            return testTicks <= 68 ? new Vector2(me.Number % 2 == 1 ? -.5f : .5f, 0) : default;
        var delta = client.CoinPosition - me.Position;
        if (delta.LengthSquared() > .24f) return Vector2.Normalize(delta);
        if (testTicks % 8 == 0) Pickup();
        return default;
    }

    public List<Vertex> Build()
    {
        frame.BeginFrame();
        if (replicas.Update(scene, client.Objects, out var display))
        {
            DisplayScene = display;
            var source = project.Module.Build(display, null, 0, false);
            if (backdrop.Length != source.Count) backdrop = new Vertex[source.Count];
            source.CopyTo(backdrop);
            backdropMotion = MotionMesh.Ranges(source).ToArray();
        }
        peakPrefabs = Math.Max(peakPrefabs, replicas.InstanceCount);
        frame.AddRange(backdrop);
        frame.Objects.AddRange(backdropMotion);
        foreach (var p in Players)
        {
            var tint = Palette[(p.Number - 1) % Palette.Length];
            var offset = new Vector3(p.Position.X, 0, p.Position.Y);
            if (visitor.Length != 0)
                frame.Objects.Add(new(p.Id, frame.Count, visitor.Length, Matrix4x4.CreateTranslation(offset)));
            foreach (var v in visitor)
            {
                bool shell = v.Color.X > .65f && v.Color.Z < .55f;
                frame.Add(v with { Position = v.Position + offset, Color = shell ? tint : v.Color });
            }
        }
        if (client.CoinAvailable)
        {
            var offset = new Vector3(client.CoinPosition.X, 0, client.CoinPosition.Y);
            foreach (var v in coin)
                frame.Add(v with { Position = v.Position + offset, Color = new(1,.67f,.03f), Metallic = .45f, Roughness = .23f });
        }
        return frame;
    }

    public object Report() => new
    {
        projectStatus = hooks?.Status(client),
        poses = replicas.PoseCount, animators = replicas.AnimatorCount, prefabs = replicas.InstanceCount, peakPrefabs,
        rigidbodies = client.Objects.Entities.Count(e => e.GetComponent<NetworkRigidbody>() != null),
        mapLoads = maps.Loads, mapPrefetchHits = maps.PrefetchHits,
        map = client.MapName, mapRevision = client.MapRevision, mapReady = client.MapReady,
        owner = client.Owner, tick = client.Tick, connected = client.Connected,
        players = Players.Select(p => new { id=p.Id, number=p.Number, x=p.Position.X, z=p.Position.Y, score=p.Score }).ToArray(),
        coinAvailable = client.CoinAvailable, corrections = client.Corrections, ping = client.Ping,
        sentBytes = client.SentBytes, receivedBytes = client.ReceivedBytes, peakPlayers, pickupAttempts,
        simulatedDrops = client.SimulatedDrops, room = Options.Room, simulatedLatency = Options.Latency, simulatedLoss = Options.Loss
    };

    public void Dispose()
    {
        maps.Dispose();
        client.Dispose();
        parent?.Dispose();
    }
}
