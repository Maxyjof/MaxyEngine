# 给共享样式建立主题变体

假设已经在设计器里给「海岸探索指南」和「展厅路线」关联同一份文本样式 section。现在希望在不改布局的情况下，把两处标题同时换成暖色，并提供一个大字号版本。

## 在 C# 中应用

引用 Maxy.Runtime。在项目工具或自己的 UI 创建逻辑中调用以下方法，传入[海岸指南](62-UIAssets.md)的项目根目录。示例只构建指南文档的控件树。

~~~csharp
static GameUI.Root CreateGuide(string projectRoot, bool useLargeText)
{
    var source = UiDocument.Load(projectRoot, "Guide.ui.json")
        ?? throw new InvalidDataException("缺少指南布局");
    var title = source.Styles.Single(s => s.Id == "section" && s.Kind == UiKind.Label);
    var warmTitle = title with { Color = "#FFD18E" };
    var warm = new UiTheme("暖色", [warmTitle]);
    var large = new UiTheme("暖色大字", [warmTitle with { FontSize = 21 }], warm.Id);
    var selected = useLargeText ? large.Id : warm.Id;
    var resolved = UiTheme.Apply(source, selected, warm, large);
    return resolved.Build();
}
~~~

调用 Apply 后，原文档保留初始外观。切换主题时从同一份原文档开始，避免上一种主题的覆盖残留。运行中的游戏如果已经由 SessionUI 加载了指南，不要再叠加同一份控件树，否则会出现重复 ID。

## 继承与校验

- 主题以样式 ID 对应原文档中的样式，控件类型必须相同。所有名称均区分大小写。
- 子主题缺少某条样式时沿父链向上查找，最后使用原文档的定义。覆盖单位是一整条样式。若仅改变字号又想保留父级颜色，可用示例中的 with 表达式从父级样式创建。
- 文本共享颜色、字号和粗体，面板共享背景与圆角。位置、绑定 ID、文本和事件保持原样。使用同一份样式的模板也会应用新外观。
- Apply 在创建结果前校验全部主题，重复名称、缺失的父主题、循环继承、错误类型和非法样式值都会引发 InvalidDataException。

## 当前边界

调用 Build 才会创建使用新外观的控件。Apply 不修改已经显示的对象，重新构建时需自行恢复输入状态。对结果调用 Save 保存的是选中主题解析后的样式，父子关系和其他变体仍由调用方维护。若要保留原始布局，请不要把结果覆盖写回原文件。

在仓库根目录运行专项测试。

~~~powershell
dotnet run -c Release --file tests/Verify-UiTheme.cs --artifacts-path work/ui-theme
~~~
