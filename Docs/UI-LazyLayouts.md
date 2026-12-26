# 按需打开背包、任务和帮助界面

常驻的血条放在默认文档或 `UI/Hud.ui.json`。帮助页保存为 `UI/Guide.lazy.ui.json`，加入一个绑定 ID 为 `closeGuide` 的按钮。游戏启动只登记按需布局文件名。第一次打开才读取 JSON、检查图片并创建控件。

在实现 `IPlaySession` 和 `IUiController` 的游戏会话中加入以下代码。将 `ShowGuide()` 绑定到帮助键或菜单按钮。

```csharp
UiLayouts layouts = null!;

public void OnUiLayouts(UiLayouts value) => layouts = value;

public void ShowGuide()
{
    var view = layouts.Load("Guide");
    // 可在此通过 view.Find<GameUI.Label>("title") 绑定文字。
}

public void OnUiEvent(string id, GameUI.Element element)
{
    if (id == "closeGuide") layouts.Unload("Guide");
}
```

- `OnUiLayouts` 每次试玩调用一次，排在常驻布局和模板初始化之后。没有常驻布局也会调用。按需文档不会再次触发会话的 `OnUiReady`。
- `Available` 给出会话启动时发现的名称，忽略大小写。传入短名称，不接受目录路径。可以用 `IsLoaded` 查询打开状态。
- 要在首次打开时应用[主题继承](63-UITheme.md)，可用 `layouts.LoadThemed("Guide", large.Id, warm, large)`。两种打开方式共用同一份活动视图。切换主题前先卸载，重新打开后需自行恢复输入状态。
- 已打开时重复 `Load` 保留输入内容和控件引用。后打开的布局排在先打开的布局之后。`Unload` 返回是否移除了界面，同时断开旧控件的事件转发。再次打开会重新读取文件。需要保留的数据请放在游戏状态中。
- 每份按需文档使用自己的样式和模板。动态实例工厂仍使用常驻文档中的模板。同时存在的控件 ID 必须唯一，冲突时打开失败。两个互斥页面可以复用 ID，切换前先关闭旧页面。
- 当前在游戏线程同步加载，首次打开大图或复杂界面可能影响帧时间。卸载不强制清空渲染端图片缓存。添加新文件后重新试玩。
- 导出会校验所有按需文档，逐个保留文件并汇总引用的 PNG。共享图片只复制一次。未打开过的错误文档也会阻止导出。

## 验证

在仓库根目录运行以下命令。省略 `--` 和之后的目录即可跳过依赖已编译 Studio、Core 播放器和模板的导出测试。

```powershell
dotnet run -c Release --file tests/Verify-UiLayouts.cs --artifacts-path work/ui-layouts -- src/Maxy.Studio/bin/Release/net10.0/win-x64
```
