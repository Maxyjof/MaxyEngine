using Maxy.Runtime;
using Maxy.Rendering;
using System.Numerics;
using System.Runtime.InteropServices;
using static System.MathF;

namespace Sandbox;

/// <summary>Small project template. It has no dependency on the editor or a physics backend.</summary>
public sealed partial class GameModule : IGameModule, ISceneGeometry, IGizmoPose, IGameCamera
{
    public bool SupportsActivation => true;
    public bool SupportsNetworkObjects => true;

    // The player template and its child meshes are controlled by the multiplayer host.
    public bool CanNetwork(Document scene, Node node)
    {
        for (int depth = 0; depth < scene.Items.Length; depth++)
        {
            if (node.Kind == "Visitor") return false;
            if (node.Parent is not Guid parent) return true;
            if (Array.Find(scene.Items, n => n.Id == parent) is not { } ancestor) return false;
            node = ancestor;
        }
        return false;
    }
    public Prefab[] Prefabs { get; } =
    [
        new("Cube","方块",.5f,2,Tint:"4DB6AF"),
        new("Sphere","球体",.55f,1.6f,Tint:"FFC142"),
        new("Cylinder","圆柱",.5f,1.9f,Tint:"5370D5"),
        new("Cone","圆锥",.65f,2.1f,Tint:"F48872"),
        new("Torus","圆环",.69f,1.9f,Tint:"FC6244"),
        new("Visitor","访客",.46f,1.7f,Tint:"EAB04D"),
        new("Plinth","展台",.27f,3.2f),
        new("Arch","拱门",1.97f,5.4f),
        new("Print","版画",1.8f,5.4f),
        new("Bench","木椅",.3f,3.5f)
    ];
    public string[] Scripts => [];
    private static readonly ObjectField VisitorSpeed = new("访客控制", "MoveSpeed", "步行速度", 4.5f, 1, 12, "m/s") { Tooltip = "控制访客步行时每秒移动的距离。" };
    private static readonly ObjectField Metallic = new("表面材质", "Metallic", "金属度", 0, 0, 1)
        { Tooltip = "控制表面的金属特性。木材和塑料用 0，裸露金属用 1。金属用底色为反射着色。" };
    private static readonly ObjectField Roughness = new("表面材质", "Roughness", "粗糙度", .7f, 0, 1)
        { Tooltip = "控制反射的清晰度。接近 0 时高光集中，接近 1 时高光宽而柔和。" };
    private static readonly ObjectField Red = new("展馆材质", "Red", "红", 0, 0, 4)
        { Tooltip = "线性颜色。红色通道超过 1.01 时按引擎的发光材质处理。" };
    private static readonly ObjectField Green = new("展馆材质", "Green", "绿", 0, 0, 4);
    private static readonly ObjectField Blue = new("展馆材质", "Blue", "蓝", 0, 0, 4);
    private static Node? Controlled(Document scene) => scene.Items.FirstOrDefault(n => n.Kind == "Visitor");
    public ObjectField[] Fields(Document scene, Node node) =>
        node.Kind == "Visitor" && Controlled(scene)?.Id == node.Id ? [VisitorSpeed, Metallic, Roughness] :
        node.Parameters.ContainsKey("Red") ? [Metallic, Roughness, Red, Green, Blue] : [Metallic, Roughness];
    private readonly Dictionary<string, Vertex[]> models;
    private readonly Dictionary<string, Vertex[]> detailed = [];
    private Vertex[] Model(Node node)
    {
        if (!node.Parameters.ContainsKey("ExhibitDetail")) return models[node.Kind];
        if (!detailed.TryGetValue(node.Kind, out var mesh))
            detailed.Add(node.Kind, mesh = new Mesh(true).Create(node.Kind));
        return mesh;
    }

    private readonly MotionMesh frame = new(40000);
    private readonly Vertex[] floor;

    public GameModule()
    {
        models = Prefabs.ToDictionary(p => p.Kind, p => new Mesh().Create(p.Kind));
        floor = new Mesh().Create("Floor");
    }

    public void Validate(Document scene)
    {
        scene.Validate();
        if (Controlled(scene) is { } visitor) _ = VisitorSpeed.Read(visitor);
        foreach (var item in scene.Items)
        {
            if (!models.ContainsKey(item.Kind)) throw new InvalidDataException($"未知预制体 {item.Kind}");
            if (item.Network != null && !CanNetwork(scene, item))
                throw new InvalidDataException($"{item.Name} 属于玩家模板，无法单独同步");
            _ = Metallic.Read(item);
            _ = Roughness.Read(item);
            if (item.Parameters.ContainsKey("Red"))
            {
                _ = Red.Read(item);
                _ = Green.Read(item);
                _ = Blue.Read(item);
            }
        }
    }

    static bool Exhibit(Document scene) => scene.Items.Any(n => n.Parameters.GetValueOrDefault("ExhibitFloor") == 1);
    static int ViewMode(Document scene) => Exhibit(scene) ? 4 : (int)(Controlled(scene)?.Parameters.GetValueOrDefault("ViewMode") ?? 0);


    public (Vector3 Target, float Yaw, float Pitch, float Distance)? EditorOrbit(Document scene) =>
        Exhibit(scene) ? (new Vector3(0, 1.55f, 0), 0, .18f, 10.5f) : null;

    public Matrix4x4 Projection(Document scene, IPlaySession? game, float aspect)
    {
        aspect = Max(.1f, aspect);
        var mode = ViewMode(scene);
        if (mode == 4)
        {
            var orbit = game as Tour;
            float angle = orbit?.Yaw ?? 0, elevation = orbit?.Pitch ?? .18f;
            var target = new Vector3(0, 1.55f, 0);
            var eyeDir = new Vector3(Sin(angle)*Cos(elevation), Sin(elevation), Cos(angle)*Cos(elevation));
            return Matrix4x4.CreateLookAt(target + eyeDir * (orbit?.Radius ?? 11), target, Vector3.UnitY)
                * Matrix4x4.CreatePerspectiveFieldOfView(.73f, aspect, .06f, 120);
        }
        if (mode == 0 || Controlled(scene) is not { } actor) return default;
        var center = GizmoMatrix(scene, game, actor).Translation;
        if (mode == 3)
        {
            const float height = 11;
            return Matrix4x4.CreateLookAt(center + Vector3.UnitY * 20, center, -Vector3.UnitZ)
                * Matrix4x4.CreateOrthographic(height * aspect, height, .05f, 300);
        }

        var tour = game as Tour;
        float yaw = tour?.Yaw ?? 0;
        float pitch = tour?.Pitch ?? InitialPitch(mode);
        var forward = new Vector3(Sin(yaw) * Cos(pitch), Sin(pitch), -Cos(yaw) * Cos(pitch));
        var eye = mode == 1 ? center + Vector3.UnitY * 1.5f : center + Vector3.UnitY * .78f - forward * 4.2f;
        return Matrix4x4.CreateLookAt(eye, eye + forward, Vector3.UnitY)
            * Matrix4x4.CreatePerspectiveFieldOfView(mode == 1 ? 1.23f : 1.01f, aspect, .06f, 300);
    }

    static float InitialPitch(int mode) => mode == 2 ? -.36f : -.09f;

    public IPlaySession Start(Document scene)
    {
        Validate(scene);
        return new Tour(scene);
    }

    public List<Vertex> Build(Document scene, IPlaySession? game, float time, bool preview)
    {
        frame.BeginFrame();
        if (!preview && !Exhibit(scene)) frame.AddRange(floor);
        // The walked offset is in world space. Propagate it to descendants without editing the authored scene.
        var inactive = scene.InactiveIds();
        foreach (var node in scene.Items)
        {
            if (inactive.Contains(node.Id)) continue;
            int start = frame.Count;
            CollectionsMarshal.SetCount(frame, start + Model(node).Length);
            var pose = GizmoMatrix(scene, game, node);
            WriteMesh(node, pose, CollectionsMarshal.AsSpan(frame)[start..]);
            if (!preview) frame.Objects.Add(new(node.Id, start, frame.Count - start, pose));
        }
        return frame;
    }

    public Vertex[] WorldVertices(Document scene, IPlaySession? game, float time, int index)
    {
        var node = scene.Items[index];
        if (scene.InactiveIds().Contains(node.Id)) return [];
        var output = new Vertex[Model(node).Length];
        WriteMesh(node, GizmoMatrix(scene, game, node), output);
        return output;
    }

    private void WriteMesh(Node node, Matrix4x4 matrix, Span<Vertex> output)
    {
        var mesh = Model(node);
        float metallic = Metallic.Read(node), roughness = Roughness.Read(node);
        if (!Matrix4x4.Invert(matrix, out var inverse))
            throw new InvalidDataException($"{node.Name} 的变换矩阵不可逆");
        var normalMatrix = Matrix4x4.Transpose(inverse);
        Vector3? tint = node.Parameters.TryGetValue("Red", out float red)
            ? new(red, node.Parameters.GetValueOrDefault("Green"), node.Parameters.GetValueOrDefault("Blue")) : null;
        for (int i = 0; i < mesh.Length; i++)
        {
            ref readonly var v = ref mesh[i];
            var normal = v.Normal == default ? default : Vector3.Normalize(Vector3.TransformNormal(v.Normal, normalMatrix));
            output[i] = new Vertex(Vector3.Transform(v.Position, matrix), tint ?? v.Color, metallic, roughness, normal);
        }
    }

    public Matrix4x4 GizmoMatrix(Document scene, IPlaySession? game, Node node)
    {
        var matrix = scene.Matrix(node);
        if (game is Tour tour && tour.Moving.Contains(node.Id))
            matrix.Translation += new Vector3(tour.Offset.X, 0, tour.Offset.Y);
        return matrix;
    }

    public void Dispose() { }

    private sealed class Tour : ILiveEditSession, ILookInput
    {
        readonly int mode;
        Vector2 spawn;
        readonly List<(Vector2 Center, Vector2 HalfSize, float Yaw)> obstacles = [];

        void UpdateObstacles(Document scene, Node actor)
        {
            if (mode is 0 or 4) return;
            spawn = new(actor.X, actor.Z);
            obstacles.Clear();
            var inactive = scene.InactiveIds();
            foreach (var n in scene.Items)
            {
                if (inactive.Contains(n.Id)) continue;
                var size = n.Kind switch
                {
                    "Plinth" => new Vector2(1),
                    "Bench" => new Vector2(1.28f, .41f),
                    "Print" => new Vector2(2.14f, .13f),
                    _ => default
                };
                if (size == default) continue;
                var m = scene.Matrix(n);
                size *= new Vector2(Vector3.TransformNormal(Vector3.UnitX, m).Length(),
                    Vector3.TransformNormal(Vector3.UnitZ, m).Length());
                obstacles.Add((new(m.M41, m.M43), size, Atan2(m.M13, m.M11)));
            }
        }

        Vector2 Walk(Vector2 position)
        {
            const float radius = .38f;
            foreach (var (center, size, yaw) in obstacles)
            {
                var local = Vector2.Transform(position - center, Matrix3x2.CreateRotation(-yaw));
                var delta = local - Vector2.Clamp(local, -size, size);
                var length = delta.Length();
                if (length > 0 && length < radius)
                    position += Vector2.Transform(delta * (radius / length - 1), Matrix3x2.CreateRotation(yaw));
            }
            return Vector2.Clamp(position, new(-6.6f, -3.7f), new(6.6f, 4.6f));
        }

        public float Radius { get; private set; } = 11;
        public float Yaw { get; private set; }
        public float Pitch { get; private set; }
        public void Look(float yawDelta, float pitchDelta)
        {
            if (mode == 4)
            {
                Yaw = Math.Clamp(Yaw + yawDelta, -1.1f, 1.1f);
                Pitch = Math.Clamp(Pitch + pitchDelta, .015f, 1.15f);
                return;
            }
            if (mode is not (1 or 2)) return;
            Yaw = IEEERemainder(Yaw + yawDelta, Tau);
            Pitch = Math.Clamp(Pitch + pitchDelta, -1.4f, mode == 2 ? .1f : 1.4f);
        }
        public Vector2 Offset { get; private set; }
        public readonly HashSet<Guid> Moving = [];
        float speed;
        bool active;
        readonly string? name;
        public Tour(Document doc)
        {
            mode = ViewMode(doc);
            Pitch = mode == 4 ? .18f : InitialPitch(mode);
            var subject = Controlled(doc);
            if (subject == null) return;
            active = !doc.InactiveIds().Contains(subject.Id);
            UpdateObstacles(doc, subject);
            speed = VisitorSpeed.Read(subject);
            name = subject.Name;
            var children = doc.Items.ToLookup(n => n.Parent);
            var pending = new Stack<Guid>();
            pending.Push(subject.Id);
            while (pending.TryPop(out var id))
            {
                Moving.Add(id);
                foreach (var n in children[id]) pending.Push(n.Id);
            }
        }
        public void ApplyEdit(Document previous, Document next)
        {
            if (Controlled(next) is not { } visitor) return;
            UpdateObstacles(next, visitor);
            speed = VisitorSpeed.Read(visitor);
            active = !next.InactiveIds().Contains(visitor.Id);
            if (Controlled(previous) is not { } prior) { Offset = default; return; }
            Offset = new(prior.X == visitor.X ? Offset.X : 0, prior.Z == visitor.Z ? Offset.Y : 0);
        }

        public string Hud => mode == 4 ? "光影展馆" : name == null ? "未设置访客" : $"Sandbox   /   {name}    ·    ΔX {Offset.X:0.0}     ΔZ {Offset.Y:0.0}";
        public string Hint => mode == 4 ? "右键环绕 · A/D 转向 · W/S 推拉镜头" : name != null && !active ? "访客已停用" : name == null ? "添加访客后可使用 WASD 移动" : mode is 1 or 2 ? "WASD 移动    右键拖动转向" : "WASD / 方向键    自由移动";
        public string? Result => null;
        public void Step(Vector2 input)
        {
            if (mode == 4)
            {
                Radius = Math.Clamp(Radius + input.Y * .065f, 5f, 13f);
                Look(input.X * .013f, 0);
                return;
            }
            if (!active) return;
            if (input.LengthSquared() > 1) input = Vector2.Normalize(input);
            Offset += Vector2.Transform(input, Matrix3x2.CreateRotation(Yaw)) * (speed / 60f);
            if (mode != 0) Offset = Walk(spawn + Offset) - spawn;
        }
        public void Dispose() { }
    }
}

internal sealed class Mesh(bool detailed = false)
{
    private readonly List<Vertex> vertices = [];
    private static Vector3 RGB(int rgb) => new Vector3(rgb >> 16, (rgb >> 8) & 255, rgb & 255) / 255f;
    private void Tri(Vector3 a, Vector3 b, Vector3 c, int rgb)
    {
        var tint = RGB(rgb);
        vertices.Add(new(a, tint)); vertices.Add(new(b, tint)); vertices.Add(new(c, tint));
    }
    private void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, int rgb)
    {
        Tri(a, b, c, rgb); Tri(a, c, d, rgb);
    }
    private void Box(float x, float y, float z, float width, float height, float depth, int color)
    {
        float w = width * .5f, d = depth * .5f;
        Vector3 a = new(x - w, y, z - d), b = new(x + w, y, z - d), c = new(x + w, y, z + d), e = new(x - w, y, z + d), h = new(0, height, 0);
        Quad(a, b, c, e, color); Quad(a + h, b + h, c + h, e + h, color);
        Quad(a, b, b + h, a + h, color); Quad(b, c, c + h, b + h, color);
        Quad(c, e, e + h, c + h, color); Quad(e, a, a + h, e + h, color);
    }
    private void Surface(int u, int v, Func<float, float, Vector3> position, int color,
        Func<float, float, Vector3>? normal = null)
    {
        var tint = RGB(color);
        Vertex Point(float a, float b) => new(position(a, b), tint, Normal: normal?.Invoke(a, b) ?? default);
        for (int i = 0; i < u; i++)
            for (int j = 0; j < v; j++)
            {
                float a = (float)i / u, b = (float)(i + 1) / u, c = (float)j / v, d = (float)(j + 1) / v;
                var p = Point(a, c); var q = Point(b, c); var r = Point(b, d); var s = Point(a, d);
                vertices.Add(p); vertices.Add(q); vertices.Add(r);
                vertices.Add(p); vertices.Add(r); vertices.Add(s);
            }
    }
    private void Pillar(float y, float r, float top, float h, int color)
    {
        Vector3 Point(float u, float t) => new((r + (top - r) * t) * Cos(Tau * u), y + h * t, (r + (top - r) * t) * Sin(Tau * u));
        int sides = detailed ? 80 : 24;
        Surface(sides, 1, Point, color, (u, _) => Vector3.Normalize(new(h * Cos(Tau * u), r - top, h * Sin(Tau * u))));
        for (int i = 0; i < sides; i++)
        {
            float a = (float)i / sides, b = (float)(i + 1) / sides;
            Tri(new(0, y, 0), Point(a, 0), Point(b, 0), color);
            if (top > 0) Tri(new(0, y + h, 0), Point(b, 1), Point(a, 1), color);
        }
    }
    private void Arc(float radius, float thickness, float centerY, float depth, int tint)
    {
        Vector3 P(float u, float d, float z) => new((radius + d) * Cos(PI * u), centerY + (radius + d) * Sin(PI * u), z * depth);
        Surface(24, 1, (a, b) => P(a, b * thickness, .5f), tint);
        Surface(24, 1, (a, b) => P(a, b * thickness, -.5f), tint);
        Surface(24, 1, (a, b) => P(a, thickness, b - .5f), tint);
        Surface(24, 1, (a, b) => P(a, 0, b - .5f), tint);
        foreach (int s in new[] { -1, 1 }) Box(s * (radius + thickness * .5f), 0, 0, thickness, centerY, depth, tint);
    }
    public Vertex[] Create(string kind)
    {
        const int ivory = 0xF3EFE2, ink = 0x26384A, brass = 0xFFB632, jade = 0x25A49F, coral = 0xF15537;
        switch (kind)
        {
            case "Floor":
                Box(0, -.42f, 0, 14, .37f, 10, 0xB79877);
                Box(0, -.055f, 0, 14, .053f, 10, 0xB7AA97);
                for (int i = -7; i < 7; i++) for (int j = -5; j < 5; j++)
                    Box(i + .5f, -.04f, j + .5f, .986f, .04f, .986f, (i + j) % 2 == 0 ? 0xE4D8BE : 0xEDDFC6);
                Box(0, -.31f, 5.005f, 14, .12f, .03f, ink);
                Box(0, -.31f, -5.005f, 14, .12f, .03f, ink);
                foreach (int s in new[] { -1, 1 })
                {
                    Box(7.005f * s, -.31f, 0, .03f, .12f, 10, ink);
                    Box(6.84f * s, .002f, 0, .08f, .01f, 9.65f, 0xAE793B);
                    Box(0, .002f, 4.8f * s, 13.68f, .01f, .08f, 0xAE793B);
                }
                break;
            case "Cube": Box(0, 0, 0, 1, 1, 1, jade); break;
            case "Sphere":
                static Vector3 Radial(float u, float v) => new(Cos(Tau * u) * Sin(PI * v), -Cos(PI * v), Sin(Tau * u) * Sin(PI * v));
                Surface(detailed ? 80 : 32, detailed ? 48 : 20, (u, v) => (Radial(u, v) + Vector3.UnitY) * .55f, brass, Radial);
                break;
            case "Cone": Pillar(0, .58f, 0, 1.3f, 0xF28068); break;
            case "Cylinder": Pillar(0, .5f, .5f, 1, 0x456ED9); break;
            case "Torus":
                Surface(detailed ? 96 : 32, detailed ? 40 : 10, (u, v) =>
                {
                    var r = .535f + .155f * Cos(Tau * v);
                    return new(r * Cos(Tau * u), .69f + r * Sin(Tau * u), .155f * Sin(Tau * v));
                }, coral, (u, v) => new(Cos(Tau * v) * Cos(Tau * u), Cos(Tau * v) * Sin(Tau * u), Sin(Tau * v)));
                break;
            case "Plinth":
                Pillar(0, .98f, .98f, .09f, ink);
                Pillar(.09f, .92f, .92f, .34f, ivory);
                Pillar(.43f, .94f, .94f, .045f, brass);
                Pillar(.475f, 1, 1, .065f, ivory);
                Box(0, .16f, .92f, .49f, .18f, .04f, ink);
                Box(0, .23f, .946f, .32f, .035f, .013f, brass);
                break;
            case "Visitor":
                Pillar(.05f, .35f, .32f, .1f, ink);
                Box(0, .15f, 0, .68f, .57f, .57f, brass);
                Box(0, .29f, .292f, .56f, .29f, .064f, ink);
                Box(0, .72f, 0, .07f, .14f, .07f, ink);
                Box(0, .86f, 0, .15f, .11f, .15f, coral);
                foreach (int s in new[] { -1, 1 })
                {
                    Box(s * .14f, .36f, .325f, .075f, .14f, .025f, ivory);
                    Box(s * .4f, .26f, 0, .12f, .28f, .28f, coral);
                }
                break;
            case "Bench":
                foreach (int s in new[] { -1, 1 }) Box(.91f * s, 0, 0, .14f, .47f, .7f, ink);
                for (int i = -1; i <= 1; i++) Box(0, .47f, i * .28f, 2.55f, .12f, .254f, 0xB76B3A);
                break;
            case "Arch":
                Arc(1.25f, .55f, 2.15f, .62f, 0x457479);
                Arc(1.2f, .065f, 2.15f, .66f, brass);
                break;
            case "Print":
                Box(0, 0, 0, 4.27f, 3.65f, .26f, ivory);
                Box(0, .51f, .157f, 2.72f, 2.78f, .085f, ink);
                Box(0, .59f, .206f, 2.58f, 2.62f, .02f, 0xF3D8AA);
                for (int i = 0; i < 24; i++)
                {
                    Vector3 Sun(int j) => new(.36f + .57f * Cos(j * Tau / 24), 2.33f + .57f * Sin(j * Tau / 24), .23f);
                    Tri(new(.36f, 2.33f, .23f), Sun(i), Sun(i + 1), coral);
                }
                Tri(new(-1.28f, .6f, .24f), new(-.44f, 2.18f, .24f), new(.95f, .6f, .24f), jade);
                Tri(new(-.81f, .6f, .25f), new(1.28f, 1.87f, .25f), new(1.28f, .6f, .25f), ink);
                for (int i = 0; i < 3; i++) Box(-.6f, .82f + .13f * i, .26f, .97f, .026f, .01f, ivory);
                break;
        }
        return vertices.ToArray();
    }
}
