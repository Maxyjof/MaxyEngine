# Maxy Studio 0.3.8 · 对象图标、启用状态与 OrbitLab

## 先试一个可改的项目

1. 执行 `pwsh -File Develop.ps1 -BuildOnly`，用 Studio 新建一个空白的 C# 项目。新模板包含 Orbit.cs 和 Sway.cs。
2. 关闭该空白项目。将仓库 `samples/OrbitLab` 里的 Main.scene 和 Prefabs 复制进这个新目录。已有作品请另建空目录，避免覆盖场景。若已拿到完整的 OrbitLab，直接打开 Game.maxy。
3. 选中「外轨道 · 金星」。场景中有轨道预览。按 F5 试玩，切换双视图调半径、角速度和倾角。内轨道的角速度为负，方向相反。WASD 移动观测员。停止后试玩调整还原。
4. 用 Rider 打开 Code/Game.csproj，编辑 Orbit.cs。脚本特性控制组件标题、图标和单位。停止试玩时保存会触发增量编译，运行时保存会在停止后重新加载。已保存在场景中的字段值优先于代码默认值。修改默认值后可在组件菜单重置。Orbit 和 Sway 的世界空间辅助线以根对象为前提。
5. 选中「星台」，关闭检查器名称左侧的开关。太阳和赤道环一起隐藏。重新启用可恢复原状态。层级搜索框可输入以下条件，后面可加空格和名称或组件关键词。

| 查询 | 含义 |
| --- | --- |
| is:inactive | 自身或祖先停用 |
| is:prefab | 有项目内快照来源的根对象 |
| is:missing | 快照源文件找不到 |
| is:script | 已挂载脚本或组件 |
| t:Orbit | 按类型或组件查找 |

## 图标规范

层级、检查器和创建菜单默认使用同一个中性灰立方体，普通功能图标基准 16 像素，描边 1.5。检查器对象入口放大，紧凑工具栏可缩小。场景文件、C#、文件夹和图片沿用文件类别图标。项目资源网格保留真实缩略图，控制台保留级别色。

单击检查器左上角的图标可指定星标、旗帜、内置角色图标或已挂载组件声明的图标。选择「自动」恢复模块的默认值。支持撤销、重做和保存。相机、灯光、音频、画布是可选图标，指定图标不会添加对应功能。

从项目内 .prefab 实例化时，根对象记录相对路径 SnapshotSource。蓝色代表有来源，红色表示来源文件缺失，停用对象降低亮度。快照独立于原文件，改动不会自动同步。可在图标菜单清除标记。项目外的文件及旧场景中无法追溯的实例不补写路径。重新刷新层级或重开项目可检查来源。不会给每个后代添加同样的徽标。

## C# 与扩展

```csharp
[EditorIcon("Rotate")]
[InspectorLabel("旋转器")]
public sealed class Turntable : Behaviour
{
    [InspectorLabel("转速", "°/s")]
    public float Speed { get; set; } = 45;
    public override void Update(float deltaSeconds)
        => Transform.Rotation = System.Numerics.Quaternion.CreateFromAxisAngle(
            System.Numerics.Vector3.UnitY, Speed * deltaSeconds * MathF.PI / 180) * Transform.Rotation;
}
```

脚本引用 Maxy.Runtime。内置键为 Object、Camera、Light、Audio、Canvas、Motion、Rotate、Star、Flag、Script。模块可在 Prefab.EditorIcon 指定默认键。项目组件也可用 `[EditorIcon("Pulse", "M1 10H5L8 3L12 17L15 10H19")]` 声明 20×20 坐标内的路径。无效几何回退脚本符号。键最长 64 字符，路径最长 2048 字符。编辑器不加载外部 SVG 文件。

反射发现和源码生成均提取图标。手动实现 IBehaviourProvider 时，在 Add 后调用 `registry.SetIcon("Turntable", "Rotate")`。通过 Playback.Icon 查询。注册表随模块生命周期释放。旧项目需更新编译引用和生成器才可使用新特性，本版不会自动覆盖已有项目的 SDK 或源码。

## 内核边界与验证

Node.Inactive 为局部停用标记。Document.InactiveIds() 迭代求出受影响子树，父节点恢复时不覆盖子节点或组件各自的开关。Playback 处理脚本回调、运行中修改和自定义 Gizmos。模块声明 SupportsActivation 后还须处理绘制、拾取和模块自己的逻辑。Sandbox 和新项目模板已经接入。Cube Run 与 Physics Playground 未接入物理体停用，检查器隐藏这一入口。

开发版可运行 `Maxy.exe --verify --verify-scripted --project "<项目目录>\Game.maxy"` 验证含脚本的场景。只对可信项目运行。常规检查用 --verify-iteration 和 --verify-all --inspect --layouts。Native.Checks 检查图标、序列化、父子停用及恢复、静态组件注册和渲染几何。
