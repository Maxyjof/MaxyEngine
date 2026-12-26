# 从 Unity 的 Canvas 到 Maxy 的第一个按钮

做一个屏幕左上角的计数面板。点一下「收集」，文字从「已收集 0」变成「已收集 1」。这次练习只需一个面板、一行文本和一个按钮。

## 先把熟悉的操作对上号

在 Unity 的 uGUI 里，你习惯在场景层级中找到 Canvas，再展开它选择按钮。在 Maxy 中，点击项目名旁的 **UI 设计**，或打开 **窗口 → UI 设计器**，在 UI 层级里选按钮。右边的检查器仍然负责改属性，中间画布负责看位置。

| 以前在 uGUI 里做的事 | 在 Maxy 里这样做 |
| --- | --- |
| 在 Canvas 下建一个 HUD 区域 | 在项目 UI 布局里添加顶层「面板」 |
| 用 RectTransform 固定在左上角 | 选面板的左上锚点，调整外边距和水平、垂直偏移 |
| 用 Vertical Layout Group 排列子项 | 面板默认从上往下排。需要并排时添加「水平布局」 |
| 把文字对象拖给脚本字段 | 填「绑定 ID」，在 `OnUiReady` 中按 ID 找到文字并保留引用 |
| 给 Button 的 On Click 配响应方法 | 游戏会话在 `OnUiEvent` 中按按钮 ID 处理点击 |
| 隐藏一组界面 | 将该面板的 `Visible` 设为 `false`，其子项也会隐藏 |

这里的画布是预览区域。布局存在项目根目录的 `UI.layout.json`，与 `Main.scene` 分开。游戏启动时，Maxy 从布局生成一棵控件树。按钮不占用场景对象，也无需添加摄像机、脚本组件或事件系统对象。做头顶血条时，选择面板的[世界跟随](59-WorldUI.md)并指定角色即可。

## 1. 先搭一个能看见的面板

1. 新建「空白 3D」项目。停止试玩后，打开「窗口 → UI 设计器」，点击「空白面板」。
2. 将面板名称设为「收集面板」，选左上锚点，水平、垂直偏移均设为 0，外边距设为 16。
3. 选中面板，点「添加 → 文本」。再选中面板，点「添加 → 按钮」。按下表填写右侧检查器。

| 控件 | 名称 | 绑定 ID | 文本 |
| --- | --- | --- | --- |
| 文本 | 数量 | `countLabel` | 已收集 0 |
| 按钮 | 收集按钮 | `collect` | 收集 |

**名称**供你在层级中阅读，**文本**给玩家看，**绑定 ID** 给 C# 使用。ID 区分大小写，整个布局内必须唯一。以后把按钮文字换成「拾取」，代码可以保持不变。

4. 切换横屏和竖屏预览，确认面板始终靠左上角。想让按钮与文字并排，可以先给面板添加「水平布局」，再在这个容器内创建两个控件。
5. 在设计器中按 Ctrl+S 保存。交互预览可以试按钮的按压反馈，实际计数要运行游戏。

## 2. 在 Rider 中接上点击事件

打开项目的 `Code/Game.csproj`，在 `GameModule.cs` 搜索 `class Tour`。空白 3D 模板的 `GameModule.Start` 会返回一个 `Tour` 实例。把接口加在这个会话类上，保留已有接口和类体。

```csharp
private sealed class Tour : ILiveEditSession, ILookInput, IUiController
```

文件顶部已有 `using Maxy.Runtime;`。将下面这些成员放进 `Tour` 的大括号内。

```csharp
private int collected;
private GameUI.Label? countLabel;

public void OnUiReady(GameUI.Root root)
{
    countLabel = root.Find<GameUI.Label>("countLabel");
    RefreshCount();
}

public void OnUiEvent(string id, GameUI.Element element)
{
    if (id != "collect" || element is not GameUI.Button) return;
    collected++;
    RefreshCount();
}

private void RefreshCount()
{
    if (countLabel != null)
        countLabel.Text = $"已收集 {collected}";
}
```

保存脚本，等 Studio 编译完成后按 F5。点三次按钮，应看到「已收集 3」。停止后再次试玩，计数会从 0 开始。运行中修改的文字只存在于这次会话，设计器保存的初始文本仍然保留。

## 3. 如果按钮看得见却没反应

- 确认在游戏试玩中操作，按钮与父面板的「可交互」已开启。
- 在 Rider 给 `OnUiReady` 加断点。没有进入时，检查接口是否加到了 `Start` 返回的会话类上，并确认项目根目录已有保存的布局。
- 如果 `countLabel` 为空，检查绑定 ID 大小写和控件类型。文本对应 `GameUI.Label`，输入框对应 `GameUI.Input`。
- 在 `OnUiEvent` 查看 `id`。点击收集按钮时应为 `collect`。更改布局后保存，再停止并重新试玩。

下一步可以试试[用滑动条调整行走速度](57-UIDesigner.md)，或了解[如何直接用 C# 创建控件](55-GameUI.md)。
