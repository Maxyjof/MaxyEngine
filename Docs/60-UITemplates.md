# UI 模板、实例与游戏事件

在一份 UI.layout.json 中，Templates 存放可复用的面板定义，Panels 放置普通面板与静态实例。C# 也可以在每次试玩时创建实例。两种实例共用相同的控件定义和事件路径。

## 从一个面板开始

1. 打开「UI 设计」。创建面板，把绑定 ID 改成容易在代码里使用的名称，如 `card`。添加文本 `name`、进度条 `hp`、按钮 `heal`。
2. 选择面板，点工具栏「模板 → 将所选面板转为模板」。原面板变为第一个实例。此操作会改变子控件的绑定路径，原先的 `hp` 改成 `card/hp`。已有代码需同步更新。可用 Ctrl+Z 撤销。
3. 从「模板 → 添加实例」放置另一个面板。给实例改一个唯一的绑定 ID，例如 `visitor`。在检查器里调整位置、宽度、外观或[跟随对象](59-WorldUI.md)。
4. 从「模板 → 编辑共享内容」进入模板。编辑内部控件后点「返回布局」，查看所有实例的变化。修改根面板的样式和位置只影响后续创建的实例。Ctrl+S 会保存整个布局，包括正在编辑的模板。
5. F5 试玩。删除层级中的一个实例不影响模板。没有静态实例引用的模板可以通过菜单删除，删除前应检查动态创建它的游戏代码。

模板直接使用原面板的 ID。面板 ID 和子控件 ID 都不能包含斜杠。模板内子控件使用局部 ID，实例之间可以重复。已有实例的父面板独立，内部控件共享设计数据，试玩时各自持有独立状态。只支持顶层面板引用模板，不支持嵌套模板、单独的跨项目资产或实例内逐属性覆盖。

## 动态添加与移除

游戏会话实现 IUiController。OnUiReady 提供静态布局，存在模板时随后调用 OnUiTemplates。以下代码假定模板包含上述三个控件。

```csharp
private UiInstances cards = null!;
public void OnUiTemplates(UiInstances instances) => cards = instances;

public void ShowEnemy(Guid actor)
{
    var panel = cards.Add("card", "guard", actor);
    panel.WorldHeight = 2;
    cards.Find<GameUI.Label>("guard", "name")!.Text = "守卫";
    cards.Find<GameUI.Progress>("guard", "hp")!.Value = 35;
}

public void OnUiEvent(string id, GameUI.Element element)
{
    if (id == "guard/heal")
        cards.Find<GameUI.Progress>("guard", "hp")!.Value += 10;
}

public void HideEnemy() => cards.Remove("guard");
```

在 OnUiTemplates 初始化管理器之后调用 ShowEnemy。实例 ID 必须唯一。Remove 解除旧事件，再使用同一 ID 会创建新状态。Clear 只移除动态实例。静态实例通过 OnUiReady 的 root.Find 查找，动态实例通过 cards.Find 查找。场景中的跟随目标失效会隐藏标记，游戏需要自行决定何时移除实例。

## 运行展厅

在仓库根目录构建 Release Studio 和模板后用 PowerShell 执行。生成器只接受不存在的目标目录。

```powershell
./samples/UITemplates/New-Demo.ps1 -Project "$PWD/work/UITemplates"
$studio = "./src/Maxy.Studio/bin/Release/net10.0/win-x64/Maxy.exe"
& $studio --project "$PWD/work/UITemplates/Game.maxy" --ui-designer
# 关闭试玩窗口后自动验证
& $studio --project "$PWD/work/UITemplates/Game.maxy" --ui-designer --verify --verify-game-ui --verify-templates
dotnet run -c Release --file tests/Verify-UiInstances.cs --artifacts-path work/ui-instances
```

访客为静态实例，海岸和山谷在运行时由 C# 创建。三张卡的初始值分别是 78、35、60。点击海岸的恢复按钮，数值变为 45。移除再添加山谷标记，海岸保持 45，山谷重置到 60。测试还检查保留的控件引用、移除后旧按钮的事件隔离和双视图切换。

下一步考虑独立模板文件、跨场景实例和共享样式。当前所有模板均随项目布局导出，因为游戏代码可以按 ID 动态创建它们。
