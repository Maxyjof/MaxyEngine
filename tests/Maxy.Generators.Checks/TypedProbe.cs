using System.Numerics;
using Maxy.Runtime;

public enum ProbeStyle { Idle, Active }

[Tooltip("测试组件")]
public sealed class TypedProbe : Behaviour, IGizmoDrawer
{
    [InspectorLabel("距离", "m")]
    [Tooltip("距离以米计。")]
    public float Distance = .5f;
    public bool Visible = true;
    [InspectorLabel("数量", "个")]
    [Tooltip("数量 \"N\"\n决定线段长度。")]
    public int Count { get; set; } = 2;
    public string Label { get; set; } = "开始";
    public ProbeStyle Style = ProbeStyle.Idle;
    public Vector2 Offset = new(1, -1);
    public Vector3 Direction { get; set; } = Vector3.UnitX;
    public Vector4 Color = Vector4.One;
    public readonly int RuntimeOnly = 7;
    [NonSerialized] public bool Temporary = true;
    public int InitOnly { get; init; }
    public static TypedProbe? Last;
    public override void Update(float deltaSeconds) => Last = this;
    public void DrawGizmos(Gizmos gizmos) => gizmos.Line(Vector3.Zero, Direction * Count);
}

internal static class TypedChecks
{
    internal static void Verify(IGameModule module, string kind, string path)
    {
        if (Playback.Tooltip(module, "TypedProbe") != "测试组件" ||
            Playback.Tooltip(module, "TypedProbe", "Distance") != "距离以米计。" ||
            Playback.Tooltip(module, "TypedProbe", "Count") != "数量 \"N\"\n决定线段长度。" ||
            Playback.Tooltip(module, "TypedProbe", "Label") != "")
            throw new Exception("Tooltip attribute metadata");
        var fields = Playback.TypedFields(module, "TypedProbe");
        if (fields.Count != 7 || fields["Count"] is not { Kind: FieldKind.Int, Unit: "个", Title: "数量", Default: "2" } ||
            fields["Visible"].Default != "true" || fields["Label"].Default != "开始" ||
            fields["Direction"].Default != "1,0,0" || fields["Offset"].Default != "1,-1" ||
            !fields["Style"].Choices.SequenceEqual(["Idle", "Active"]) ||
            Playback.Catalog(module)["TypedProbe"]["Distance"] != .5f || Playback.Title(module, "TypedProbe", "Distance") != "距离")
            throw new Exception("Typed metadata or member filtering failed");
        fields["Style"].Choices[0] = "Corrupt";
        if (Playback.TypedFields(module, "TypedProbe")["Style"].IsValid("Corrupt"))
            throw new Exception("Mutable metadata escaped");
        var node = new Node("试验", kind) { Components = new() { ["TypedProbe"] = new() { ["Distance"] = 9 } } }
            .WithTypedValue("TypedProbe", "Label", "原始文本\n☀")
            .WithTypedValue("TypedProbe", "Direction", "0,0,2")
            .WithTypedValue("TypedProbe", "Color", "0.1,0.2,0.3,1")
            .WithTypedValue("TypedProbe", "Offset", "-4,3")
            .WithTypedValue("TypedProbe", "Count", "5")
            .WithTypedValue("TypedProbe", "Style", "Active")
            .WithTypedValue("TypedProbe", "Visible", "false");
        new Document([node]).Save(path);
        var saved = Document.Load(path, module);
        var copy = PrefabSnapshot.Capture(saved, node.Id, module).Instantiate(new Document([]), module);
        copy.Items[0].TypedComponents["TypedProbe"]["Label"] = "副本";
        using var run = Playback.Start(module, saved);
        run.Step(Vector2.Zero);
        if (TypedProbe.Last is not { Visible: false, Label: "原始文本\n☀", Style: ProbeStyle.Active, Count: 5, Distance: 9 } current ||
            current.Offset != new Vector2(-4, 3) || current.Direction != new Vector3(0, 0, 2) || current.Color != new Vector4(.1f, .2f, .3f, 1))
            throw new Exception("Typed fields failed to roundtrip");
        var lines = new List<GizmoLine>();
        Playback.CollectGizmos(module, saved, null, new HashSet<int>(), false, true, lines, message => throw new Exception(message));
        if (lines.Single().To != new Vector3(0, 0, 10)) throw new Exception("Gizmo field mismatch");
        var live = new Document([node.WithTypedValue("TypedProbe", "Count", "-9")]);
        Playback.ApplyEdit(module, run, saved, live);
        if (current.Count != -9 || saved.Items[0].TypedComponents["TypedProbe"]["Count"] != "5")
            throw new Exception("Typed live edit leaked into scene");
        foreach (var (key, value) in new[] { ("Count", "3.5"), ("Style", "1"), ("Direction", "1,2,NaN"), ("Color", "1,2,3"),
                     ("Offset", "1,2,3"), ("Visible", "yes"), ("Missing", "x") })
        {
            try
            {
                Playback.ApplyEdit(module, run, live, new Document([node.WithTypedValue("TypedProbe", key, value)]));
                throw new Exception("Invalid value accepted for " + key);
            }
            catch (InvalidDataException) { }
        }
        if (current.Count != -9) throw new Exception("Invalid edit changed live values");
        var defaults = node with { TypedComponents = [] };
        Playback.ApplyEdit(module, run, live, new Document([defaults]));
        if (current.Count != 2 || !current.Visible || current.Label != "开始") throw new Exception("Reset failed");
        Console.WriteLine("PASS typed fields, scene/clone isolation, validation, live edit, reset and gizmos");
    }
}
