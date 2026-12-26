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
4. 点击交互预览，在路线区域滚动。滚动视图按纵向排版，适合短列表，暂未做长列表虚拟化。
5. 保存后按 F5。左上按钮和场景前排的书本标牌都能开关右侧指南。面板淡出时立即停止鼠标点击。按钮可设置悬停和按压的过渡时间，单位毫秒，0 关闭，上限 5000。世界跟随面板继续采用视锥裁剪。
6. 使用 Rider 打开 Code/Game.csproj 查看游戏会话中的 [BindUI 自动绑定](61-UIBindings.md)。点击事件修改 Visible，控件树保留滚动位置。

## 文件与运行时

主布局 UI.layout.json 可选。设计器可新建和切换 UI 目录顶层的 *.ui.json。切换前先保存或重载。每个文件独立编辑，运行时按主布局、文件名字典序合并。模板与样式在各自文件中定义和引用，合并后只有一份根对象。跨文件的面板、控件 ID、模板名及样式名请分别保持唯一。所有布局合并后有 4 MiB 上限。当前不支持按需卸载某个文件。

导出时将经过验证的文档合并到一份 UI.layout.json。只复制布局和模板引用的 PNG，写入 Packages.txt。纯代码按路径动态引用的图片需要另行提供。源码生成器负责控件引用，不生成可视化事件逻辑，也不要求反射。

## 三维标牌原型

UiSurface 定义一个局部 XY 矩形。示例使用同一矩形建立书本图标的几何和点击范围。Studio 和播放器把游戏画面的归一化指针位置、已绘制的相机矩阵交给 IUiSurfaceInput.PressSurface。TryPick 返回 UV、逻辑像素、世界位置、正反面和从近裁剪面起算的距离。传入最近遮挡距离可以限制拾取，示例没有接入物理遮挡查询，遮挡物背后可能依然可点。

当前标牌使用 Vulkan 场景几何，点击整个面板触发一个动作。后续需要离屏渲染任意 UI 树到纹理、深度遮挡拾取、逐控件焦点与拖动捕获、脏区域更新。动画仍需时间轴、关键帧和过渡状态机。当前世界跟随 HUD 与三维标牌均可独立使用。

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

Studio 验证采用游戏视图中的标牌投影点和视图边角调用拾取，覆盖共享样式、撤销、滚动、回调、淡出禁用点击、淡入恢复和双视图。播放器验证覆盖导出、启动和渲染，尚未在播放器中模拟物理鼠标点击。
