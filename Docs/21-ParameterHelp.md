# 参数单位与悬停帮助

在检查器中将鼠标停在参数名上约 450 毫秒。第一行显示名称和可选单位，正文解释用途，末行保留拖动或输入提示。点击并拖动数值标签时提示会收起。设置和场景工具使用同一套帮助样式。参数帮助也会写入控件的无障碍说明。

## 写自己的组件

新建可编程项目，在 Code 目录中新建 Turntable.cs。将下方代码保存后，等编辑器编译完成，在检查器添加「转台」。将转速改为 90，按 F5 可以看到四秒一圈的效果。

```csharp
using Maxy.Runtime;
using System.Numerics;

[InspectorLabel("转台")]
[Tooltip("让物体绕 Y 轴持续旋转。")]
public sealed class Turntable : Behaviour
{
    [InspectorLabel("转速", "°/s")]
    [Tooltip("每秒转过的角度。设为 45 时，8 秒一圈。负值反向。")]
    public float Speed { get; set; } = 45;

    public override void Update(float deltaSeconds)
    {
        float radians = Speed * deltaSeconds * MathF.PI / 180;
        Transform.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, radians)
            * Transform.Rotation;
    }
}
```

- `[InspectorLabel("转速")]` 只改显示名，输入框不留单位列。省略整个特性则使用成员名。字段和可读写属性都可以使用这两个特性。
- 第二个参数是显示文本。引擎不会根据 Speed 猜单位，也不会执行单位换算或范围校验。输入框里写 `360/8` 得到 45，单位无需输入。上例的弧度换算由组件自己完成。
- `[Tooltip]` 独立生效，可以标在组件类、公开的可编辑字段和属性上。没有说明时，默认检查器展示成员名和默认值。帮助随代码注册，无需修改场景，也不会被存成每个实例的数据。
- 显式注册的模块在注册成员后调用 `registry.SetTooltip("Turntable", "Speed", "每秒转过的角度。")`，第二个参数传 null 则描述组件。模块定义的 ObjectField 可以通过对象初始化器设置 Tooltip 属性。
- 已有项目若提示找不到 Tooltip，先备份，再对照新版空项目更新 Code/SDK 中配套的运行库与生成器。编辑器扩展还需匹配的 Editor/SDK/Maxy.Editor.dll。重新编译脚本。升级 SDK 不会自动给旧脚本补写解释。

## 读懂 Sandbox 的单位

| 参数 | 单位 | 实际含义 |
| --- | --- | --- |
| Pulse.Speed | rad/s | 正弦相位每秒增加的弧度。非零时周期为 2π / 角频率的绝对值。设为 2，约 3.14 秒一轮。 |
| Pulse.Amplitude | 倍 | 相对初始大小的变化幅度。0.15 对应 85% 到 115%。缩放系数下限为 0.001。 |
| Spin.Speed | °/s | 每秒绕 Y 轴旋转的角度。45 表示八秒一圈。 |

## 扩展窗口

默认绘制和 `gui.FloatField(field, "角速度")` 会读取组件声明的说明与单位。自定义控件由扩展作者提供说明。例如在 EditorWindow.OnGUI 中使用 Avalonia 控件：

```csharp
var caption = new Avalonia.Controls.TextBlock { Text = "轨迹分段" };
gui.SetTooltip(caption, "轨迹分段", "仅控制预览的平滑度，绘制时限制在 8 到 256 段。");
gui.Control(caption);
```

说明优先写清改变数值会发生什么，再补充边界、常见误区或一个容易验证的例子。可参考 Unity 的 [TooltipAttribute](https://docs.unity3d.com/2022.3/Documentation/ScriptReference/TooltipAttribute.html) 和 [GUIContent.tooltip](https://docs.unity3d.com/2022.3/Documentation/ScriptReference/GUIContent-tooltip.html)。
