namespace Maxy.Runtime;

/// <summary>A creation recipe. No template identity or constraints persist in the project.</summary>
public sealed record ProjectTemplate(string Id, string Name, string Category, string Description, string SourceScene,
    string SceneContent, BuildSettings Settings, int ViewMode = 0, string Dimension = "3D")
{
    public static IReadOnlyList<ProjectTemplate> All { get; } = Array.AsReadOnly<ProjectTemplate>(
    [
        new("empty", "空白 3D", "基础", "从空场景开始，保留天空、阳光和基础阴影。", "Main.scene",
            "空场景", new()),
        new("collect", "星星收集", "玩法", "使用 WASD 或方向键在平面地图上收集星星。正交镜头，适合学习二维移动与拾取。",
            "Flat.scene", "像素角色、星星和草地", new() { Lighting = new(Sky: false, Shadows: false, Fog: 0) }, Dimension: "2D"),
        new("first-person", "第一人称", "玩法", "从角色视线探索展厅。按住右键转动视角，使用 WASD 相对镜头移动。",
            "Gallery.scene", "第一人称控制器和展厅", new(), 1),
        new("third-person", "第三人称", "玩法", "镜头跟随角色。按住右键环绕观察，使用 WASD 相对镜头移动。",
            "Gallery.scene", "访客、跟随镜头和展厅", new(), 2),
        new("top-down", "俯视角", "玩法", "使用 WASD 或方向键控制角色。正交镜头从正上方跟随，适合俯视动作游戏。",
            "Gallery.scene", "访客、俯视镜头和展厅", new(), 3),
        new("multiplayer", "多人游戏", "联机", "从顶栏「联机」启动双人试玩。检查日晷上的网络组件，调整同步策略。",
            "Gallery.scene", "多人出生点与联网日晷", new() { Packages = new(Network: PackageMode.Enabled) }),
        new("gallery", "实时全局光照", "渲染", "移动展品即可观察间接光和软件反射的变化，无需烘焙。", "Gallery.scene",
            "访客、日晷、版画和长椅", new() { Lighting = new(RealtimeGI: true, Reflections: true) }),
        new("ray-tracing", "实时光追反射", "渲染", "优先使用 Vulkan Ray Query 计算实时镜面反射。不支持的设备自动回退到软件反射。",
            "Gallery.scene", "金属球、日晷与光照展厅", new() { Lighting = new(RealtimeGI: true, Reflections: true, HardwareRayTracing: true) })
    ]);

    public PackagePlan Preview => PackagePlan.Compose(Settings.Packages, Settings.Lighting, false, false, null);

    public static ProjectTemplate Find(string id) => All.FirstOrDefault(t => t.Id == id)
        ?? throw new ArgumentException($"未知项目模板 {id}。可选项为 {string.Join(", ", All.Select(t => t.Id))}。");
}
