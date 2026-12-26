using Maxy.Runtime;
using Maxy.Rendering;

namespace Maxy.Studio;

sealed partial class Studio
{
    const string Carton = "M10 1L19 5.5V14.5L10 19L1 14.5V5.5Z M1 5.5L10 10L19 5.5 M10 10V19 M5 3.5L14 8";
    sealed record PackageInfo(string Id, string Title, string Group, string Icon, string Color,
        string Description, string Usage, string[] Files, string? Requires = null);

    static readonly PackageInfo[] Catalogue =
    [
        new("core", "核心与组件", "基础", Cube, "ACB9D1", "实体、组件、变换和世界生命周期。所有游戏对象与自定义 C# 行为都依赖此模块。", "游戏脚本直接使用 Maxy.Core 的类型。所有播放器均包含此包。", ["Maxy.Core.dll"]),
        new("runtime", "场景运行时", "基础", "M1 1H8V7H1Z M12 13H19V19H12Z M4 7V16H12", "ACB9D1", "加载项目、场景和游戏模块，执行脚本生命周期与游戏循环。", "独立游戏读取 Game.maxy 和启动场景时使用。", ["Maxy.Runtime.dll"], "core"),
        new("vulkan", "Vulkan 渲染", "基础", "M1 3H19V15H1Z M7 18H13 M10 15V18 M10 5L15 12H5Z", "ACB9D1", "统一的 Vulkan 1.3 渲染设备、网格与基础光照通道。", "当前桌面播放器通过该模块绘制场景，增强着色器可单独配置。", ["Maxy.Graphics.Vulkan.dll", "Silk.NET.Vulkan.dll"], "core"),
        new("player", "桌面播放器", "基础", PlayPath, "ACB9D1", "Windows x64 游戏窗口、输入、帧调度和画面显示。", "当前桌面播放器使用 Avalonia。独立服务器不需要游戏窗口。", ["Maxy.Player.dll", "Avalonia.Controls.dll"], "runtime"),
        new("network", "多人联机", "联机", PlayersIcon, "7CB6FF",
            "在独立游戏中加入多人房间。提供玩家同步、所有权、预测校正、同步集合和远程调用。",
            "选择自动时，网络组件、脚本或联机资源会引入此包。专服和中继独立运行。", ["Maxy.Networking.dll", "Maxy.Networking.Runtime.dll", "LiteNetLib.dll"]),
        new("prefabs", "网络预制体", "联机", Carton, "7CB6FF",
            "包含服务端可动态生成的预制体资源，客户端按内容标识匹配并创建可视层级。",
            "把资源放到项目的 NetworkPrefabs 目录。关闭后请移除依赖这些资源的生成请求。", ["NetworkPrefabs/*.prefab"], "network"),
        new("maps", "多人场景轮换", "联机", "M1 4L7 1L13 4L19 1V16L13 19L7 16L1 19Z M7 1V16 M13 4V19", "7CB6FF",
            "将项目根目录中的额外场景加入构建，供多人试玩、地图切换与后台预取使用。",
            "关闭后只分发启动场景。开启时确保客户端和专服使用相同文件。", ["*.scene"], "network"),
        new("gi", "实时全局光照", "渲染", "M10 4A6 6 0 1 0 10 16A6 6 0 1 0 10 4 M10 0V2 M10 18V20 M0 10H2 M18 10H20 M2 2L4 4 M16 16L18 18 M2 18L4 16 M16 4L18 2", "F1C378",
            "为动态间接光照加入体素与探针计算着色器。运行时更新光照，无需手动烘焙。",
            "在环境与光照中设置运行效果。关闭此包也会移除依赖它的屏幕空间 GI。", [..ShaderPacks.RealtimeGI]),
        new("screen", "屏幕空间 GI", "渲染", "M1 2H19V15H1Z M6 18H14 M10 15V18 M4 12L9 7L12 10L16 6", "F1C378",
            "从当前画面补充近处间接光，结合逐对象运动重投影和时间降噪，减少光照闪烁。",
            "启用时一并包含实时 GI。移除此包仍可保留探针光照。", [..ShaderPacks.ScreenGI], "gi"),
        new("reflection", "软件反射", "渲染", "M10 1V19 M7 4L1 15H7Z M13 4L19 15H13Z", "F1C378",
            "使用软件查询生成实时反射，可在缺少硬件光追功能的设备上作为回退。",
            "若只打包硬件光追，不支持 Ray Query 的显卡将关闭反射。", [..ShaderPacks.SoftwareReflections]),
        new("ray", "硬件光线追踪", "渲染", "M1 3L10 16L19 3 M3 16H17 M10 3V13 M15 4L19 3L19 7", "F1C378",
            "在支持 Vulkan Ray Query 的显卡上使用实例化加速结构查询镜面反射和镜内阴影。",
            "推荐同时保留软件反射。在环境与光照中开启实时反射和优先硬件光追。", [..ShaderPacks.HardwareReflections]),
        new("geometry", "虚拟几何", "渲染", "M10 1L19 6L10 11L1 6Z M1 10L10 15L19 10 M1 14L10 19L19 14", "F1C378",
            "加入 GPU 网格簇筛选、分级细节选择和页面请求。大网格可使用异步磁盘预取。",
            "在质量与运行中启用虚拟几何并调整页预算。关闭后使用普通几何绘制。", [..ShaderPacks.VirtualGeometry]),
        new("debug", "运行时调试接口", "调试", "M1 2H19V18H1Z M4 6L8 10L4 14 M10 14H16", "8CD7BD",
            "允许 Studio、CLI 和 MCP 连接运行中的游戏，查看对象、脚本参数、日志与性能数据。",
            "启动时仍需 --debug-web，按 F8 查看临时令牌。默认仅监听本机。正式发行建议关闭。", ["Maxy.Player · DebugWebHost"]),
        new("web", "网页检查器", "调试", "M1 2H19V18H1Z M1 7H19 M4 4.5H5 M7 4.5H8 M7 7V18", "8CD7BD",
            "附带可在浏览器中打开的检查器页面，支持场景搜索、编辑、暂停和日志筛选。",
            "仅使用 Studio 或命令行调试时可移除此页面，保留运行时调试接口。", ["DebugWeb/index.html"], "debug")
    ];

    static bool? Choice(PackageSettings p, string id) => id switch
    {
        "core" or "runtime" or "vulkan" or "player" => true,
        "network" => p.Network == PackageMode.Auto ? null : p.Network == PackageMode.Enabled,
        "prefabs" => p.Prefabs, "maps" => p.Maps, "gi" => p.RealtimeGI, "screen" => p.ScreenGI,
        "geometry" => p.VirtualGeometry, "reflection" => p.SoftwareReflections, "ray" => p.HardwareReflections,
        "debug" => p.WebDebug, "web" => p.WebDebug && !p.ApiOnly,
        _ => throw new ArgumentOutOfRangeException(nameof(id))
    };

    static PackageSettings Choose(PackageSettings p, string id, bool? value) => id switch
    {
        "network" => p with { Network = value switch { true => PackageMode.Enabled, false => PackageMode.Disabled, _ => PackageMode.Auto },
            Prefabs = value == false ? false : p.Prefabs, Maps = value == false ? false : p.Maps },
        "prefabs" => p with { Prefabs = value, Network = value != false && p.Network == PackageMode.Disabled ? PackageMode.Auto : p.Network },
        "maps" => p with { Maps = value, Network = value != false && p.Network == PackageMode.Disabled ? PackageMode.Auto : p.Network },
        "gi" => p with { RealtimeGI = value, ScreenGI = value == false ? false : p.ScreenGI },
        "screen" => p with { ScreenGI = value, RealtimeGI = value == true && p.RealtimeGI == false ? true : p.RealtimeGI },
        "geometry" => p with { VirtualGeometry = value },
        "reflection" => p with { SoftwareReflections = value },
        "ray" => p with { HardwareReflections = value },
        "debug" => p with { WebDebug = value == true, ApiOnly = value == true && (!p.WebDebug || p.ApiOnly) },
        "web" => p with { WebDebug = value == true || p.WebDebug, ApiOnly = value != true && p.WebDebug },
        _ => throw new ArgumentOutOfRangeException(nameof(id))
    };

    static bool Included(PackageInfo item, PackagePlan plan) => item.Id switch
    {
        "core" or "runtime" or "vulkan" or "player" => true,
        "network" => plan.Network, "maps" => plan.Maps, "prefabs" => plan.Prefabs,
        "debug" => plan.WebDebug, "web" => plan.Browser,
        _ => plan.Assets.Contains("Shaders/" + item.Files[0])
    };
}
