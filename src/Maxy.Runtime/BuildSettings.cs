using System.Text.Json;
using System.Text.Json.Serialization;

namespace Maxy.Runtime;

public enum BuildBackend { Managed, NativeAot }

/// <summary>Project-wide launch and export options. Window dimensions are Avalonia logical units.</summary>
public sealed record BuildSettings(
    BuildBackend Backend = BuildBackend.Managed, string WindowTitle = "", int Width = 1280, int Height = 800,
    bool Fullscreen = false, bool ShowHud = false, string ExecutableName = "",
    bool Resizable = true, bool AllowFullscreenSwitch = true, bool RunInBackground = false,
    bool ShowHints = false, int TargetFrameRate = 60, int MaxRenderHeight = 1080)
{
    public PackageSettings Packages { get => field ?? new(); init; } = new();
    public Maxy.Rendering.LightingSettings Lighting { get => field ?? new(); init; } = new();

    [JsonIgnore] public int MaxRenderWidth => MaxRenderHeight * 16 / 9;
    const string FileName = "ProjectSettings.json";
    static readonly JsonSerializerOptions Json = new(Document.Json)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter<BuildBackend>(allowIntegerValues: false) }
    };

    private static readonly ProjectJson Codec = new(Json);
    public static BuildSettings Load(string projectRoot)
    {
        var path = Path.Combine(projectRoot, FileName);
        try
        {
            var settings = JsonSerializer.Deserialize(File.ReadAllText(path), Codec.BuildSettings)
                ?? throw new InvalidDataException($"{FileName} 不能为空。");
            settings.Validate();
            return settings;
        }
        catch (FileNotFoundException) { return new(); }
        catch (JsonException ex) { throw new InvalidDataException($"{FileName} 格式错误，检查 {ex.Path}。", ex); }
    }

    public void Save(string projectRoot)
    {
        Validate();
        var path = Path.Combine(projectRoot, FileName);
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(this, Codec.BuildSettings));
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }

    public void Validate()
    {
        if (!Enum.IsDefined(Packages.Network)) throw new InvalidDataException("功能包设置无效。");
        Lighting.Validate();
        if (!Enum.IsDefined(Backend)) throw new InvalidDataException("未知构建后端。");
        if (TargetFrameRate is < 24 or > 240)
            throw new InvalidDataException("质量与运行中的目标帧率范围为 24–240。");
        if (MaxRenderHeight is not (540 or 720 or 900 or 1080 or 1440 or 2160))
            throw new InvalidDataException("不支持的内部渲染分辨率上限。");
        if (Width is < 640 or > 3840 || Height is < 480 or > 2160)
            throw new InvalidDataException("窗口宽度范围为 640–3840，高度范围为 480–2160。");
        if (WindowTitle is null || WindowTitle.Length > 128 || WindowTitle.Any(char.IsControl))
            throw new InvalidDataException("窗口标题不得超过 128 个字符或包含控制字符。");
        if (ExecutableName is null || ExecutableName.Length > 80)
            throw new InvalidDataException("可执行文件名不得超过 80 个字符。");
        if (ExecutableName.Length != 0) ValidateExecutable(ExecutableName);
    }

    internal static void ValidateExecutable(string name)
    {
        string device = name.Split('.')[0].TrimEnd().ToUpperInvariant();
        if (device is "" or "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
            (device.Length == 4 && device[..3] is "COM" or "LPT" && "0123456789¹²³".Contains(device[3])) ||
            name != name.Trim() || name.EndsWith('.') || name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
            name.Any(c => char.IsControl(c) || "<>:\"/\\|?*".Contains(c)))
            throw new InvalidDataException("请输入合法的 Windows 文件名，省略路径和 .exe 扩展名。");
    }

    public void EnsureSupported()
    {
        Validate();
        if (Backend == BuildBackend.NativeAot)
            throw new NotSupportedException("Native AOT 暂不支持动态加载游戏模块。请在构建设置中选择 Managed 后再导出。");
    }
}
