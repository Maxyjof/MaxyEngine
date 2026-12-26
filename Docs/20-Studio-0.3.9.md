# Maxy Studio 0.3.9 · 编辑与扩展

## 从轨道实验室开始

直接打开 OrbitLab-039 的 Game.maxy。若从仓库开始，执行 `pwsh -File Develop.ps1 -BuildOnly` 后新建一个空白 C# 项目，关闭项目，将 samples/OrbitLab 的 Main.scene 与 Prefabs 复制到该新项目并重新打开。新模板已经附带游戏脚本、独立编辑器项目和轨道实验室源码。请只打开可信项目，打开后会在本机执行项目代码。

1. 选中「外轨道 · 金星」，在角速度框输入 `360/8`，提交后角速度为每秒 45 度。打开「工具 → 轨道实验室」可看到周期为 8 秒。点「角速度加倍」后按 Ctrl+Z 撤销。
2. 在层级搜索 `t:Orbit`，按 Ctrl 多选两个轨道对象，在半径输入 `*=1.1`。每个半径在自己的原值上增加 10%。清空搜索后拖动行可调整父级或同级顺序。对象的局部变换会随之调整。
3. 按 F5，切到双视图，调整方向、轨迹分段、中心偏移和轨迹开关。停止后恢复试玩前的场景。轨道与摆动示例的世界坐标辅助线适用于根对象。
4. 改游戏逻辑时用 Rider 打开 Code/Game.csproj。改工具时打开 Editor/Editor.csproj，编辑 OrbitTools.cs。可把「角速度加倍」改成「角速度三倍」并将 `*=2` 改为 `*=3`。保存后等待重载，再次打开工具窗口。

### 单项指南

- [数学表达式、相对计算、多对象提交与错误处理](NumericExpressions.md)
- [层级拖放、解除父级与世界变换](Hierarchy.md)
- [字段类型、序列化与命令行](TypedFields.md)

## 扩展 API

扩展程序集使用 Maxy.Editor，游戏项目只引用运行时 API。编译器会从 Editor/ 递归读取 C# 文件，跳过 SDK、bin、obj、点号目录和重解析点。扩展可引用游戏类型、Maxy.Editor、Maxy.Runtime 与 Avalonia 的主控件程序集。扩展程序集在 Studio 内存中编译并加载，不复制到游戏 Bin。命令行和播放器不加载 Editor/。

在 Editor/ 下新建一个 .cs 文件可加入以下窗口。菜单方法必须为公开静态同步方法，接收一个 EditorContext 参数。窗口类和检查器类必须公开且可用无参构造函数创建。

```csharp
using Maxy.Editor;

public sealed class ObjectList : EditorWindow
{
    [MenuItem("工具/对象列表")]
    [ToolbarItem("对象列表")]
    public static void Open(EditorContext context) => context.ShowWindow<ObjectList>();

    public override string Title => "对象列表";

    public override void OnGUI(EditorContext context, EditorGUI gui)
    {
        foreach (var obj in context.Objects)
            gui.Button(obj.Name, () =>
            {
                context.Select(obj.Id);
                context.FrameSelection();
            });
    }
}
```

- `CustomEditor(typeof(Orbit))` 对应派生自 `Maxy.Editor.Editor` 的类。在 OnInspectorGUI 中调用 gui.DrawDefaultInspector() 追加默认字段，省略调用即可替换默认字段。对象标题、组件开关和脚本来源由宿主保留。
- `CustomPropertyDrawer(typeof(Orbit), nameof(Orbit.Speed))` 对应 PropertyDrawer。OnGUI 可使用 gui.FloatField，沿用表达式、拖动和历史记录。自定义绘制用于单选。多选沿用支持混合值的内置字段。
- gui.Label、gui.Button 和 gui.Control 分别提供文字、回调按钮和 Avalonia 控件入口。界面按需重建，窗口实例可保存状态，Dispose 用于解绑外部事件。每种窗口只开一份，当前为独立窗口。
- context.Read 与 context.Set 使用对象 ID、组件名和字段名。浮点数支持数学表达式。其他类型使用字段文档中的字符串格式。请在按钮或菜单回调里写入，绘制期间禁止改场景。单次 Set 对应一次可撤销修改。
- 工具栏直接显示前三条扩展按钮，多余项进入扩展菜单。扩展菜单可手动重编译、打开 Rider、在本次会话停用或恢复本项目扩展。

## 热更新与边界

编辑器扩展源码保存后单独编译。只有扩展文件变化时，编译失败会保留上一套可用工具。游戏程序集替换后需要重新绑定类型，旧工具窗口会关闭。错误可在控制台定位。游戏脚本在试玩期间的更新仍推迟至停止后。编译项目需要 .NET 10 SDK。

编辑器内置编译器支持纯 C# 与代码创建的 Avalonia 控件。任意 NuGet 包、项目自定义 MSBuild 步骤和 .axaml 编译未接入内存编译器。扩展和宿主同进程，加载上下文不提供权限隔离。自定义 Avalonia 控件应自行清理订阅。

已有项目不会自动覆盖源码和 SDK。可在新目录创建 0.3.9 项目，对照更新 Code/SDK 和 Editor/，保留自定义游戏脚本。OrbitTools 依赖新模板的 Orbit 组件，使用其他模块时请替换为自己的工具。不要将扩展源码放入 Code/。

## 验证入口

- `Maxy.exe --verify-all --inspect --layouts` 验证三个内置项目与编辑操作。
- `Maxy.exe --verify-iteration` 在临时项目里验证字段编辑、热更新、故障恢复、控制台与撤销。
- `Maxy.exe --verify --verify-scripted --verify-extensions --project "<OrbitLab-039 目录>\Game.maxy"` 专用于带工具和轨道场景的示例。检查菜单、工具栏、检查器、属性绘制、窗口修改、撤销和程序集隔离。
