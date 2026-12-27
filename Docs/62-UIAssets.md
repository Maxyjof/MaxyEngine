# 多布局、共享样式与海岸指南

## 直接试用

在仓库根目录准备好 Studio、SDK 和四个播放器变体后，执行以下 PowerShell 命令。生成器要求新的目标目录。

```powershell
./Develop.ps1 -BuildOnly -WithPlayers
$demo = Join-Path $PWD "work/CoastGuide"
./samples/UIAssets/New-Demo.ps1 -Project $demo
$d = Resolve-Path src/Maxy.Studio/bin/Release/net10.0/win-x64
& "$d/Maxy.exe" --project "$demo/Game.maxy" --ui-designer
```

1. 顶栏点「布局 → Guide.ui.json」。选中「海岸指南」，拖八个手柄中的一个调整大小。橙线提示画布中心、安全区和其他面板的对齐位置。Alt 暂停智能吸附，Shift 按网格取整，Esc 取消，Ctrl+Z 撤销。
2. 选择「海岸探索指南」文本调整字号。它和「展厅路线」都关联 section 样式，改一处即可同时更新两处。点「样式 → 取消关联并保留外观」可单独修改。面板共享背景和圆角，文本共享颜色、字号和粗体。可从当前外观创建样式。
3. 图片控件可选择项目 UI 目录内的 PNG。九宫格设 0 时保持比例，正整数代表四边保留的原图像素宽度。示例用插画和分隔线分别演示两种效果。单张图片最大 16 MiB，边长最多 4096。
4. 点击交互预览，在路线区域滚动。滚动视图按纵向排版，适合短列表，长列表使用 [VirtualList](UIVirtualList.md)。
5. 保存后按 F5。左上按钮和海岸服务台的第一个按钮都能开关右侧指南。第二个按钮打开十万行展品目录，点选任意一行会更新标题。面板淡出时立即停止鼠标点击。按钮可设置悬停和按压的过渡时间，单位毫秒，0 关闭，上限 5000。世界跟随面板继续采用视锥裁剪。
6. 使用 Rider 打开 Code/Game.csproj 查看游戏会话中的 [BindUI 自动绑定](61-UIBindings.md)。点击事件修改 Visible，控件树保留滚动位置。

## 文件与运行时

主布局 UI.layout.json 可选。设计器可新建和切换 UI 目录顶层的 *.ui.json。切换前先保存或重载。每个文件独立编辑，运行时按主布局、文件名字典序合并。模板与样式在各自文件中定义和引用，合并后只有一份根对象。跨文件的面板、控件 ID、模板名及样式名请分别保持唯一。所有布局合并后有 4 MiB 上限。新建布局时勾选「由代码按需加载」，生成的 *.lazy.ui.json 单独保存，支持[按需打开和卸载](UI-LazyLayouts.md)。

导出时将常驻文档合并到一份 UI.layout.json，另行校验和复制每个按需文档。只复制布局和模板引用的 PNG，写入 Packages.txt。纯代码按路径动态引用的图片需要另行提供。源码生成器负责控件引用，不生成可视化事件逻辑，也不要求反射。

## 三维服务台

在游戏会话上实现 IUiSurfaceSource。Surface 定义局部 XY 矩形、世界变换和整数像素尺寸（每边 1 至 4096）。SurfaceUI 保留一棵独立的 GameUI.Root。修改按钮文案、可见性或其他内容后递增 SurfaceRevision。只移动面板时无需递增。默认局部 +Z 朝前，DoubleSided 允许从背面查看和点击。

Studio 和播放器把控件离屏绘制到预乘透明度的 BGRA 缓冲区，Vulkan 按场景深度合成。屏幕 HUD 优先接收输入。三维按钮用最近一帧的可见像素和相机矩阵拾取，透明区、被不透明几何挡住的区域和禁用按钮不触发。实现 IUiSurfaceSource 时由控件处理点击，旧版 IUiSurfaceInput 仅供自绘几何使用。

海岸示例的第二块三维面板控制游客的步行速度。按住滑块并拖出面板，数值仍会跟随指针，直到松手。勾选「锁定速度」后滑条禁用。把鼠标移到下方的操作提示上，滚轮可以翻阅提示。按 WASD 对比速度变化。

### 同时显示多个面板

会话实现 `IUiSurfaceGroup`，通过 `Surfaces` 提供 0 到 8 个 `IUiSurfaceSource`。已有单面板会话可保留原来的接口，在初始化完成后将自身和新面板加入列表。实现两个接口时只读取列表。以下代码摘自[示例工程生成器](../samples/UIAssets/Console.cs.txt)的初始化流程。

```csharp
public IReadOnlyList<IUiSurfaceSource> Surfaces { get; private set; } = [];

// 在 CreateSign 中调用。this 提供服务台，Controls 提供速度面板。
Surfaces = [this, new Controls(this)];
```

每个面板各自持有控件树与版本号。绘制时按每个像素的深度从远到近合成，完全透明处可点击后面的面板，半透明处由前面的面板接收输入。深度完全相同时，列表靠后的面板优先。拖动开始后捕获指针，移出轨道会把数值限制在范围内。移除面板、禁用滑块、失去捕获或暂停会结束拖动。

目前支持 Button、Toggle、Slider 和 Scroll 滚轮操作。文本输入、键盘焦点和复杂列表交互请放在屏幕 HUD。内容更新会重绘发生变化的面板，移动同尺寸面板可复用原像素。需要支持计算着色器的 Vulkan 队列，所有面板的 BGRA 字节总量须在显卡单个存储缓冲区范围内。

## 展品目录和指南

在「样式」菜单选择「深海薄荷」或「暮色琥珀」，即可调整当前布局的共享样式颜色，Ctrl+Z 撤销。示例代码用 [LoadThemed](63-UITheme.md) 让目录继承标题外观并覆盖卡片背景。标题和关闭按钮在 Catalogue.lazy.ui.json，列表由游戏代码按需创建。关闭时同时移除两者。右侧指南通过[关键帧](UIAnimation.md)滑入，保留原有滚动位置。

## 复测

```powershell
& "$d/Maxy.exe" --project "$demo/Game.maxy" --ui-designer --verify --verify-game-ui --verify-assets
& "$d/Maxy.exe" --verify-iteration
dotnet run -c Release --project tests/Maxy.UiBindings.Checks
foreach ($name in "UiAssets","UiImages","UiSurface","UiInstances","WorldUI") {
    dotnet run -c Release --file "tests/Verify-$name.cs" --artifacts-path "work/assets-$name"
}
dotnet run -c Release --file tests/Verify-UiDocument.cs --artifacts-path work/assets-UiDocument -- $d
```

Studio 验证覆盖双面板拾取、滑条拖动、速度锁定、提示滚动、目录主题、卸载重开、淡入淡出和双视图。运行以下命令可检查显卡深度遮挡和独立播放器的开关拾取。播放器验证按开关中心投影坐标调用输入处理程序，完成后检查导出目录中的 game.png。

```powershell
dotnet run -c Release --project tests/Maxy.UiSurface.Checks
dotnet run -c Release --file tests/Verify-UiCompositor.cs --artifacts-path work/ui-gpu
$export = & "$d/Tools/Cli/Maxy.Cli.exe" export --project $demo | ConvertFrom-Json
& $export.data.executable --verify --verify-surface speedLock
```
