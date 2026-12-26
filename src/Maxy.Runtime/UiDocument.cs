using System.Text.Json;
using System.Text.Json.Serialization;
using UI = Maxy.Runtime.GameUI;

namespace Maxy.Runtime;

public enum UiKind { Panel, Row, Column, Label, Button, Toggle, Slider, Progress, Input, Dropdown }

/// <summary>Authored data only. Changing the display name or moving a control does not affect its ID.</summary>
public sealed record UiNode(
    string Name = "", bool Visible = true, bool Enabled = true, string Tooltip = "",
    double Margin = 16, double Padding = 12, double Radius = 6, double Spacing = 8,
    string Background = "#DF20242C", string Text = "", string Placeholder = "",
    double FontSize = 14, string Color = "#F1F4F8", double Max = 100)
{
    [JsonRequired] public string Id { get; init; } = Guid.NewGuid().ToString("N");
    [JsonRequired] public UiKind Kind { get; init; }
    public UiNode[] Children { get; init => field = value ?? []; } = [];
    public double? Width { get; init; }
    public double? Height { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? WorldTarget { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double WorldHeight { get; init; }
    public UI.Anchor Anchor { get; init; }
    public double X { get; init; }
    public double Y { get; init; }
    public bool Bold { get; init; }
    public bool Checked { get; init; }
    public double Value { get; init; }
    public double Min { get; init; }
    public string[] Options { get; init => field = value ?? []; } = ["选项 1", "选项 2"];
    public int Index { get; init; }
}

/// <summary>Optional callback target implemented by the game's IPlaySession. No method-name reflection.</summary>
public interface IUiController
{
    void OnUiReady(UI.Root root) { }
    void OnUiEvent(string id, UI.Element element) { }
}

/// <summary>One instance per play session. Keep bindings and user input when a code-owned overlay changes.</summary>
public sealed class SessionUI
{
    readonly IGameUI? source;
    readonly UI.Root? layout;
    UI.Root? last, combined;

    public SessionUI(string projectRoot, IPlaySession session)
    {
        source = session as IGameUI;
        combined = layout = UiDocument.Load(projectRoot)?.Build(session as IUiController);
    }

    public UI.Root? Current
    {
        get
        {
            var next = source?.Interface;
            if (!ReferenceEquals(next, last))
            {
                last = next;
                combined = UI.Root.Combine(layout, next);
            }
            return combined;
        }
    }
}

public sealed record UiDocument
{
    public const string FileName = "UI.layout.json";
    const int MaxBytes = 4 * 1024 * 1024;
    [JsonRequired] public UiNode[] Panels { get; init; } = [];

    static readonly ProjectJson Json = new(new JsonSerializerOptions(Document.Json)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        Converters =
        {
            new JsonStringEnumConverter<UiKind>(allowIntegerValues: false),
            new JsonStringEnumConverter<UI.Anchor>(allowIntegerValues: false)
        }
    });

    public static UiDocument? Load(string projectRoot)
    {
        var path = Path.Combine(projectRoot, FileName);
        try
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException($"{FileName} 不能是链接。");
            using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            CheckSize(file.Length);
            var document = JsonSerializer.Deserialize(file, Json.UiDocument)
                ?? throw new InvalidDataException($"{FileName} 不能为空。");
            document.Validate();
            return document;
        }
        catch (FileNotFoundException) { return null; }
        catch (JsonException e) { throw new InvalidDataException($"{FileName} 格式错误，请检查 {e.Path}。", e); }
    }

    public void Save(string projectRoot)
    {
        Validate();
        var bytes = JsonSerializer.SerializeToUtf8Bytes(this, Json.UiDocument);
        CheckSize(bytes.Length);
        var path = Path.Combine(projectRoot, FileName);
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }

    static void CheckSize(long length)
    {
        if (length > MaxBytes) throw new InvalidDataException($"{FileName} 超过 4 MiB。");
    }

    public void Validate()
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        if (Panels == null) throw new InvalidDataException("面板列表不能为空值。");
        foreach (var panel in Panels) Visit(panel, 0);

        static bool In(double v, double low, double high) => v >= low && v <= high;
        static bool Color(string? s) => s is { Length: 7 or 9 } && s[0] == '#' && s.AsSpan(1).IndexOfAnyExcept("0123456789ABCDEFabcdef") < 0;

        void Visit(UiNode n, int depth)
        {
            if (n == null || n.Children == null) throw new InvalidDataException("控件或子项列表不能为空值。");
            if (depth >= 24 || ids.Count >= 2048) throw new InvalidDataException("布局最多支持 24 层和 2048 个控件。");
            if (string.IsNullOrWhiteSpace(n.Id) || n.Id.Length > 128 || n.Id.Trim() != n.Id || n.Id.Any(char.IsControl))
                throw new InvalidDataException("控件 ID 应为 1–128 个字符，不能含控制字符或首尾空白。");
            if (!ids.Add(n.Id)) throw new InvalidDataException($"重复的控件 ID「{n.Id}」。");
            void Require(bool condition, string message)
            {
                if (!condition) throw new InvalidDataException($"控件「{n.Id}」{message}");
            }

            Require(Enum.IsDefined(n.Kind) && Enum.IsDefined(n.Anchor), "类型或锚点无效。");
            Require((depth == 0) == (n.Kind == UiKind.Panel), "面板只能放在顶层，其他控件必须属于面板。");
            Require(n.Kind is UiKind.Panel or UiKind.Row or UiKind.Column || n.Children.Length == 0, "不能包含子控件。");
            Require(n.Text != null && n.Name != null && n.Placeholder != null && n.Tooltip != null, "文字不能为空值。");
            Require(n.Width == null || In(n.Width.Value, 1, 32768), "宽度应为 1–32768 或自动。");
            Require(n.Height == null || In(n.Height.Value, 1, 32768), "高度应为 1–32768 或自动。");
            Require(n.WorldTarget != Guid.Empty && (n.WorldTarget == null ? n.WorldHeight == 0 :
                n.Kind == UiKind.Panel && In(n.WorldHeight, -10000, 10000)), "世界跟随需要有效的面板目标和 ±10000 内的局部高度。");
            Require(In(n.X, -32768, 32768) && In(n.Y, -32768, 32768), "偏移超出 ±32768。");
            Require(In(n.Margin, 0, 4096) && In(n.Padding, 0, 4096) && In(n.Radius, 0, 4096) && In(n.Spacing, 0, 4096),
                "间距和圆角应为 0–4096。");
            Require(In(n.FontSize, 6, 512), "字号应为 6–512。");
            Require(Color(n.Color) && Color(n.Background), "颜色应为 #RRGGBB 或 #AARRGGBB。");
            Require(double.IsFinite(n.Value) && double.IsFinite(n.Min) && double.IsFinite(n.Max), "数值必须有限。");
            if (n.Kind == UiKind.Slider)
                Require(n.Min < n.Max && In(n.Value, n.Min, n.Max) && double.IsFinite(n.Max - n.Min), "滑条范围或初值无效。");
            if (n.Kind == UiKind.Progress)
                Require(n.Max > 0 && In(n.Value, 0, n.Max), "进度值必须在 0 和正的最大值之间。");
            if (n.Options == null || n.Options.Any(s => s == null)) throw new InvalidDataException($"控件「{n.Id}」选项不能为空值。");
            if (n.Kind == UiKind.Dropdown)
                Require(n.Options.Length is >= 1 and <= 256 && !n.Options.Any(string.IsNullOrWhiteSpace) &&
                    n.Index >= -1 && n.Index < n.Options.Length, "请选择有效的下拉索引并提供 1–256 个非空选项。");
            foreach (var child in n.Children) Visit(child, depth + 1);
        }
    }

    public UI.Root Build(IUiController? controller = null)
    {
        Validate();
        var root = new UI.Root(Panels.Select(p => (UI.Panel)Create(p)).ToArray());
        controller?.OnUiReady(root);
        return root;

        UI.Element Create(UiNode node)
        {
            UI.Element element = null!;
            void Notify() => controller?.OnUiEvent(node.Id, element);
            UI.Element[] Children() => node.Children.Select(Create).ToArray();
            element = node.Kind switch
            {
                UiKind.Panel => new UI.Panel(node.Anchor, new UI.Column(Children()) { Spacing = node.Spacing })
                {
                    WorldTarget = node.WorldTarget, WorldHeight = node.WorldHeight,
                    X = node.X, Y = node.Y, Margin = node.Margin, Padding = node.Padding,
                    Radius = node.Radius, Background = node.Background
                },
                UiKind.Column => new UI.Column(Children()) { Spacing = node.Spacing },
                UiKind.Row => new UI.Row(Children()) { Spacing = node.Spacing },
                UiKind.Label => new UI.Label(node.Text) { Bold = node.Bold, Color = node.Color, FontSize = node.FontSize },
                UiKind.Button => new UI.Button(node.Text, Notify),
                UiKind.Toggle => new UI.Toggle(node.Text, node.Checked, _ => Notify()),
                UiKind.Slider => new UI.Slider(node.Value, node.Min, node.Max, _ => Notify()),
                UiKind.Progress => new UI.Progress(node.Value, node.Max),
                UiKind.Input => new UI.Input(node.Text, node.Placeholder, _ => Notify()),
                UiKind.Dropdown => new UI.Dropdown(node.Options, node.Index, _ => Notify()),
                _ => throw new InvalidDataException($"未知的 UI 类型 {node.Kind}")
            };
            element.Apply(node);
            return element;
        }
    }
}
