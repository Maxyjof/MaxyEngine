# 游戏 UI 设计器

停止试玩，在「窗口 → UI 设计器」中编辑项目根目录的 `UI.layout.json`。没有布局时可以从示例起步。保存后再按 F5 加载。未保存布局的项目不会自动带上示例 UI。

1. 从左侧层级添加面板与子控件。可复制、删除、上下移动、撤销和重做。用右侧检查器设置名称、绑定 ID、提示、颜色和布局。
2. 选择横屏或竖屏预览尺寸，在九点锚点中选择定位基准。在画布拖动根面板，按住 Shift 吸附到 8 像素网格，Esc 取消拖动。子控件按 Row 或 Column 排列。数值框可输入数学表达式。
3. 「交互预览」试用控件。玩法回调需要在游戏会话中实现，保存后进入试玩验证。若布局文件被外部修改，先处理自己的未保存改动再重载。

## 给滑条接上 C# 逻辑

给滑条绑定 ID `speed`，范围设为 0 到 100，给文字绑定 ID `objective`。游戏会话实现 `Maxy.Runtime.IUiController`，引用 `using Maxy.Runtime;` 并加入以下成员。把运动代码里的速度常量替换为 `walkSpeed`。

```csharp
private GameUI.Label? speedLabel;
private float walkSpeed = 7.2f;

public void OnUiReady(GameUI.Root root)
{
    speedLabel = root.Find<GameUI.Label>("objective");
    if (root.Find<GameUI.Slider>("speed") is { } slider)
        OnUiEvent("speed", slider);
}

public void OnUiEvent(string id, GameUI.Element element)
{
    if (id != "speed" || element is not GameUI.Slider slider) return;
    walkSpeed = (float)slider.Value / 10;
    if (speedLabel != null) speedLabel.Text = $"行走速度 {slider.Value:0}%";
}
```

布局可与 [C# 创建的 UI](55-GameUI.md) 共存。Studio 和桌面播放器共享布局加载与控件展示。保存会校验文件并原子替换，导出时仅包含项目实际存在的有效布局。当前每项目一个布局，尚未支持运行时热编辑、任意子控件自由定位和世界空间画布。

## 验证

```powershell
$dir = "src/Maxy.Studio/bin/Release/net10.0/win-x64"
dotnet run -c Release --file tests/Verify-UiDocument.cs --artifacts-path work/ui-tests -- $dir
& "$dir/Maxy.exe" --verify --verify-iteration
```

文档与导出检查通过 25 项。Studio 迭代检查覆盖缩放画布上的拖动、撤销重做、预览和保存重载。另在有游戏回调的 UIPlayground 项目使用 `--verify --verify-game-ui --verify-ui-events --project "<项目目录>/Game.maxy"` 验证速度滑条、指示器、开始按钮及双视图状态。下一步完善多分辨率布局与子控件拖动。
