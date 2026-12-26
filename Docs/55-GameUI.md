# 游戏 UI 控件

「窗口 → 游戏 UI 控件」提供交互菜单和计分面板。可以输入角色名、选择目的地、拖动滑条、切换提示并点击出发。右侧代码来自同一份示例，可以复制到自己的项目中。

## 自己做一个计分板

新建 2D 星星收集项目，在 Rider 中打开 Code/Game.csproj。GameModule.cs 中的 FlatGame 同时实现 IPlaySession 和 IGameUI。将下面的成员放入自己的游戏会话，拾取时调用 AddPoint。文件开头加入 `using UI = Maxy.Runtime.GameUI;`，会话实现 `Maxy.Runtime.IGameUI`。

```csharp
readonly UI.Label score = new("星星  0");
int points;
UI.Root? ui;
public UI.Root Interface => ui ??= new UI.Root(
    new UI.Panel(UI.Anchor.TopLeft, score) { Padding = 10, Margin = 12 });
void AddPoint() => score.Text = $"星星  {++points}";
```

Root 持有面板，Panel 支持九个锚点，可调间距、圆角和背景色。Row 和 Column 提供水平与垂直布局。Label、Button、Toggle、Slider、Progress、Input 和 Dropdown 支持运行中刷新。保持根对象稳定，只修改值即可保留输入焦点。需要改变布局时替换根对象。项目只依赖纯 C# 模型，Studio 与桌面播放器复用 Avalonia 展示代码。控件使用逻辑像素，预览跟随输出区域定位。[UI 设计器](57-UIDesigner.md)支持拖动根面板和横竖屏预览。暂未提供世界空间画布或自动多分辨率缩放策略。

## 区分游戏内容和开发诊断

过去顶栏的角色名、坐标以及底部快捷键来自 IPlaySession.Hud 与 Hint 的宿主叠层。默认关闭。从游戏视图点「诊断」只影响 Studio。从项目设置启用「开发诊断」影响独立播放器。已有工程如果明确保存了 ShowHud=true，请在对应设置关闭。暂停、连接错误和结算仍可临时显示。项目自定义面板不受诊断开关影响。

## 复现

先运行 [模板测试](44-Packages.md)。启动 Maxy.exe 时传入 --verify-iteration 可验证控件输入、选项、滑条、开关、按钮、进度和计分。传入 --verify --verify-game-ui --project 加工程路径可检查单视图、双视图、停止后销毁并保存截图。分别使用 collect-sample 和 third-person-sample。验证以代码触发实际控件事件，未覆盖所有输入法、触摸设备及 DPI。

参考 [Unity UI Toolkit](https://docs.unity3d.com/cn/6000.0/Manual/ui-systems/introduction-ui-toolkit.html)。
