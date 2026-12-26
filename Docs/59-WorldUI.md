# UI 空间与对象跟随

同一个布局允许多个面板。创建血条、路标和对话气泡时，可以直接用设计器里的文本、进度条与按钮。所有面板共用控件树、绑定 ID、事件和 C# 会话。

| 显示方式 | 锚定位置 | 用途 | 状态 |
| --- | --- | --- | --- |
| 屏幕固定 | 游戏画面的九点锚点 | 背包、准星、任务列表 | 可用 |
| 世界跟随 | 对象局部坐标经游戏相机投影的点 | 姓名、头顶血条、目标提示 | 可用 |
| 世界表面 | 三维空间中的平面或模型表面 | 操作台、墙上的显示屏 | 规划中 |

## 给角色加一个头顶血条

1. 在场景中放入角色。停止试玩，点「UI 设计」，添加面板、文本和进度条。
2. 选中顶层面板，在「布局 → 显示方式」选择「世界跟随」，再选「跟随对象」。同名对象可看短 ID 区分。绑定使用完整的场景对象 ID，改名后仍有效。
3. 设「局部高度」为 1.85。这个值沿对象局部 Y 轴计算，受父级、旋转和缩放影响。面板底部中心对准投影点。垂直偏移填 -6 可再上移 6 个逻辑像素。
4. 设计时画布中心代表对象投影点。拖面板改变水平和垂直像素偏移。Ctrl+S 保存后按 F5 查看实际位置。目标或父级被停用、目标缺失、投影点越出视锥时，标记隐藏。
5. 对于屏幕固定的 HUD，用原有九点锚定。两种面板互相独立。

示例的 78/100 血量用于展示。在实现 IUiController 的游戏会话里缓存进度条，在伤害或治疗逻辑中调用 SetHealth。

```csharp
private GameUI.Progress? hp;
public void OnUiReady(GameUI.Root root) => hp = root.Find<GameUI.Progress>("hp");

private void SetHealth(double current, double maximum)
{
    if (hp != null && maximum > 0)
        hp.Value = Math.Clamp(current / maximum, 0, 1) * hp.Max;
}
```

## 展厅示例和复测

仓库根目录执行 PowerShell。准备已构建模板的 Release Studio，使用尚不存在的项目目录。

```powershell
$d = Resolve-Path src/Maxy.Studio/bin/Release/net10.0/win-x64
$demo = Join-Path $PWD 'work/WorldUI'
& "$d/Tools/Cli/Maxy.Cli.exe" new --template gallery --project $demo
if ($LASTEXITCODE) { throw "创建失败" }
Copy-Item samples/WorldUI/UI.layout.json $demo
& "$d/Maxy.exe" --project "$demo/Game.maxy" --ui-designer
# 关闭手动试玩窗口后执行
& "$d/Maxy.exe" --project "$demo/Game.maxy" --ui-designer --verify --verify-game-ui --verify-world-ui
dotnet run -c Release --file tests/Verify-WorldUI.cs --artifacts-path work/world-ui-tests
```

自动化覆盖切换显示方式、改选对象、撤销、停用与改名、对象移除和恢复、角色移动、离开视锥后返回、固定 HUD 和双视图。单独的数学测试覆盖正交与透视、六个裁剪面、异常矩阵和布局读写。播放器已通过导出启动及画面检查。

## 实现边界和升级顺序

当前按游戏相机的投影矩阵定位，按游戏画面而非整个窗口计算坐标。控件保持屏幕尺寸，不随距离缩放。标记绘制在场景上层，墙体不会遮住它。设计画布没有三维场景背景。项目只加载一个 UI.layout.json，示例对象 ID 属于展厅，复制到其他项目需重选对象。

1. 已支持文档内的[模板与实例](60-UITemplates.md)，同一份血条模板可以给多个角色独立绑定数据和事件。后续再拆分独立布局资源。
2. 为跟随标记增加可选遮挡、距离淡出、优先级和重叠处理。游戏若允许透墙任务提示，可按面板关闭遮挡。避免每帧同步读取 GPU 深度。
3. 为三维终端新增世界表面承载方式。复用布局和事件，把控件渲染到纹理并由 Vulkan 材质显示。场景深度负责遮挡，射线命中 UV 转回逻辑坐标。需要验证背面、输入焦点、拖拽捕获、DPI、动态纹理分辨率和静止时停止重绘。
4. 为复用布局提供共享样式、状态动画和可选 C# 源码生成绑定，保留纯代码构建与 Native AOT 路径。
