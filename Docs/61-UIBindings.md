# C# 自动绑定 UI 控件

在设计器里选中控件，给「绑定 ID」填一个稳定的名字。C# 通过 `[BindUI]` 标记要缓存的字段或属性，编译时生成 `BindUI` 方法。游戏拿到界面后调用一次即可。按帧刷新文本和进度时直接写入已绑定的成员。

## 给访客状态卡绑定血量

在[模板示例](60-UITemplates.md)的 `Code/GameModule.cs` 中找到嵌套的 `Tour`，把声明改为 `private sealed partial class Tour : ILiveEditSession, ILookInput, IUiController`。保留原有代码，确认外层 `GameModule` 也声明了 `partial`。文件顶部引用 `using Maxy.Runtime;`。

在类中添加下列成员，替换原来的 `OnUiReady` 方法，保留原来定义的 `hudRoot` 字段和其他回调。

```csharp
[BindUI("hp")] private GameUI.Progress health = null!;
[BindUI("name")] private GameUI.Label? title;

public void OnUiReady(GameUI.Root root)
{
    hudRoot = root;
    BindUI(root, "visitor");
    health.Value = 88;
    if (title != null) title.Text = "访客 01";
}
```

按 F5。访客的进度条应从 88 开始，海岸和山谷保留各自的数值。这里的第二个参数限定实例作用域，`hp` 对应 `visitor/hp`。如果直接使用普通面板，调用 `BindUI(root)` 并填写完整 ID。省略特性参数时默认取 C# 成员名，区分大小写。

## 动态实例

给每个实例创建独立的绑定对象。保留 `Add` 返回的面板即可绑定动态控件，静态布局的根节点只包含预先放置的控件。

```csharp
public sealed partial class CardView
{
    [BindUI("hp")] public GameUI.Progress Health { get; private set; } = null!;

    public static CardView Create(UiInstances cards, Guid actor)
    {
        var panel = cards.Add("card", actor.ToString("N"), actor);
        var view = new CardView();
        view.BindUI(new GameUI.Root(panel), panel.Id);
        return view;
    }
}
```

移除实例后丢弃对应的绑定对象。重新创建同名实例或替换控件树后也需重新绑定。点击回调仍由 `OnUiEvent` 处理。

## 校验与排错

- **MAXY201** 要求声明绑定成员的类及其外层类型均为非泛型的 `partial class`，不支持文件局部类型。
- **MAXY202** 要求成员为可写实例字段或属性，类型继承自 `GameUI.Element`。
- **MAXY203** 表示 ID 为空、含控制字符或有首尾空白。
- **MAXY204** 表示当前类的 `BindUI` 名称被占用。

编译时校验 C# 声明，绑定时校验实际布局。开启可空引用类型后，`GameUI.Label?` 找不到匹配控件时会得到 null。必需成员绑定失败会抛出含控件路径、期望类型和成员名的 `InvalidOperationException`。生成代码先查完所有必需控件，再依次赋值。属性 setter 中的自定义异常由游戏自行处理。

生成代码使用强类型 `root.Find<T>` 调用，不扫描程序集。Studio 增量编译器和项目的 MSBuild Analyzer 都要加载新版 `Maxy.Generators`。测试工程位于 `tests/Maxy.UiBindings.Checks`。

```powershell
dotnet run -c Release --project tests/Maxy.UiBindings.Checks
# 负向测试应编译失败，并分别报告 MAXY201 到 MAXY204
dotnet build -c Release tests/Maxy.UiBindings.Checks -p:DefineConstants=INVALID_UI
```
