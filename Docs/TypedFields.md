# 组件字段与序列化

在新建的 C# 项目中，将下面的类保存为 `Code/Patrol.cs`。在检查器里给一个普通对象添加「巡逻」组件，按 F5 可以测试修改速度、移动方向和启用开关。脚本控制局部坐标，停止试玩时恢复编辑场景。

```csharp
using System.Numerics;
using Maxy.Runtime;

public enum Direction { Forward, Backward }

[InspectorLabel("巡逻")]
public sealed class Patrol : Behaviour
{
    [InspectorLabel("移动")] public bool Moving = true;
    [InspectorLabel("速度", "m/s")] public float Speed { get; set; } = 2;
    [InspectorLabel("方向")] public Direction Travel = Direction.Forward;
    [InspectorLabel("轴向")] public Vector3 Axis = Vector3.UnitX;
    [InspectorLabel("编号")] public int MarkerId = 7;
    [InspectorLabel("名称")] public string Label = "海岸";
    [InspectorLabel("范围")] public Vector2 Range = new(0, 3);
    [InspectorLabel("颜色")] public Vector4 Tint = Vector4.One;

    public override void Update(float dt)
    {
        if (!Moving) return;
        var sign = Travel == Direction.Forward ? 1 : -1;
        Transform.Position += Axis * (Speed * sign * dt);
    }
}
```

## 哪些数据会进入场景

公开、可写的实例字段，以及公开可读可写的实例属性都参与注册。支持继承自用户基类的成员。静态、只读、常量、索引器、init 属性、私有 setter 和标注 `[NonSerialized]` 的字段会被忽略。组件自身的 `Enabled` 使用独立的组件开关。建议将计时器与缓存设为私有。

注册时从无参构造得到的样例读取默认值。构造函数和属性访问器应避免操作场景或产生副作用。构造期间尚未挂载实体。场景里没有覆盖的字段沿用当前默认值。更改已保存字段的名字或类型前需要迁移旧值，运行时会拒绝找不到成员或格式错误的覆盖。

| C# 类型 | 存储位置 | 格式示例 |
| --- | --- | --- |
| float | Components | JSON 数字 2.5 |
| bool | TypedComponents | `true` 或 `false` |
| int | TypedComponents | `2147483647` |
| string | TypedComponents | 原始文本，包括空格。null 初始值按空字符串处理 |
| enum | TypedComponents | 区分大小写的成员名，例如 `Forward` |
| System.Numerics.Vector2 / Vector3 / Vector4 | TypedComponents | `1,0,-2.5` 等，元素数量须与维度一致 |

非 float 的覆盖以 JSON 字符串保存。使用英文逗号和小数点，向量只允许有限数值。枚举默认值须为已声明的单个成员。当前不支持匿名位标志组合、数组、任意嵌套对象、资源引用或可空值类型。只添加非 float 字段的组件也需要在 `Components` 中存在同名空对象。

```json
{
  "Name": "巡逻点",
  "Kind": "Cube",
  "Components": { "Patrol": { "Speed": 3.5 } },
  "TypedComponents": {
    "Patrol": { "Travel": "Backward", "MarkerId": "12", "Axis": "0,0,1" }
  }
}
```

## 编程接口

- `Playback.Catalog(module)` 保留组件列表和浮点属性。用 `Playback.TypedFields(module, "Patrol")` 查看其余成员的显示名、单位、类型、默认值和枚举选项。
- `node.TypedValue("Patrol", field)` 会合并覆盖值与默认值。写入前调用 `field.IsValid(text)`，再用 `node.WithTypedValue("Patrol", field.Name, text)` 得到新的节点。
- 自动注册支持源码生成和动态反射。旧版 SDK 仍只生成浮点属性信息。手动实现 `IBehaviourProvider` 时，在 `registry.Add` 后调用 `registry.AddTyped<Patrol, int>("Patrol", "MarkerId", "编号", "", 7, static (p, v) => p.MarkerId = v)`。Native AOT 使用生成或显式注册的 setter。
- 命令行 `project` 返回 `typedFields` 元数据，`get` 在各组件下返回解析默认值后的 `typedFields`。例如 `Maxy.Cli set --project . --id 巡逻点 --component Patrol --field Axis --value "0,0,1"` 默认只预览。确认后在编辑器关闭时加 `--save` 保存。MCP 通过相同场景命令处理字符串值，整数和布尔值也接受对应 JSON 类型。

## 验证

`Maxy.Generators.Checks` 对照源码生成与反射路径。两条路径均测试类型筛选、标签单位、枚举元数据隔离、场景存取、快照复制、运行中修改与恢复默认值、自定义 Gizmos、非法值拒绝。`Maxy.Native.Checks` 在微软 Native AOT 下运行同一组字段检查。`Maxy.Automation.Checks` 检查命令行设置、完整 Int32 精度和移除组件时清除覆盖值。
