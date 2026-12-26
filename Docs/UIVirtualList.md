# 固定行高虚拟列表

展品目录、排行榜和背包索引可以使用 `GameUI.VirtualList`。它按行号获取文本，只创建可见区域和上下各一行缓冲所需的按钮。需要为每行放置图片、滑条或复杂容器的短列表仍可用 `GameUI.Scroll`。

在游戏会话上实现 `IGameUI`。将以下代码放入已有的会话类，并在构造函数中调用一次 `CreateCatalogue()`。

```csharp
public GameUI.Root Interface { get; private set; } = null!;

private void CreateCatalogue()
{
    var selected = new GameUI.Label("请选择展品");
    var exhibits = new GameUI.VirtualList(
        100_000,
        i => $"海岸展品  {i + 1:D6}",
        i => selected.Text = $"已选第 {i + 1} 件展品",
        rowHeight: 28)
    {
        Id = "exhibits", Height = 140, Width = 180
    };
    Interface = new GameUI.Root(
        new GameUI.Panel(GameUI.Anchor.BottomLeft, new GameUI.Column(selected, exhibits)));
}
```

- 行号从零开始。滚动时按需调用文本函数，请避免在函数内执行文件读写或网络访问。
- 鼠标点击直接激活。获得焦点后用上、下、Home、End 移动选择，Enter 激活。
- 改变数据数量后设置 `Count`。排序或文本发生变化但行数没变时调用 `InvalidateRows()`。选择状态按行号保存，若需跟随业务 ID，请自行更新 `SelectedIndex`。
- 默认视口高 180，默认行高 30，允许行高 20 至 1024。列表按行复用控件，不要给每项预先创建按钮。
- 当前提供 C# API 和单行文本，未提供可视化任意行模板。

在仓库根目录执行 `dotnet run -c Release --project tests/Maxy.UiList.Checks`，可用 Avalonia 无头窗口验证一百万行的滚动、选择、数据缩减和空列表。执行 `dotnet run -c Release --file tests/Verify-UiVirtualList.cs` 可额外验证可见区算法和边界。
