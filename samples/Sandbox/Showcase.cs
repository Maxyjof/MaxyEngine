using System.Numerics;
using Maxy.Runtime;

namespace Sandbox;

[EditorIcon("Motion")]
[InspectorLabel("浮动")]
[Tooltip("沿 Y 轴上下往复运动。")]
public sealed class Bob : Behaviour
{
    [InspectorLabel("角频率", "rad/s")]
    [Tooltip("控制每秒变化的弧度数。设为 2 时，约 3.14 秒完成一次循环。设为 0 时保持初始值。")]
    public float Speed { get; set; } = 2f;
    [InspectorLabel("振幅", "m")]
    [Tooltip("离起始高度的最大距离。设为 0.25 时，上下共移动 0.5 米。")]
    public float Amplitude { get; set; } = .25f;
    private float time;
    private float baseY;
    public override void Start() => baseY = Transform.Position.Y;
    public override void Update(float deltaSeconds)
    {
        time += deltaSeconds;
        Transform.Position = Transform.Position with { Y = baseY + Amplitude * MathF.Sin(time * Speed) };
    }
}

[EditorIcon("Rotate")]
[InspectorLabel("自转")]
[Tooltip("让物体绕 Y 轴持续旋转。")]
public sealed class Spin : Behaviour, IGizmoDrawer
{
    public void DrawGizmos(Gizmos g)
    {
        if (!g.IsSelected) return;
        var center = new Vector3(0, .7f, 0);
        g.Color = 0x55E9FF;
        g.Circle(center, Vector3.UnitY, .94f);
        var tip = center + Vector3.UnitX * .94f;
        var back = Vector3.UnitZ * MathF.Sign(Speed) * .17f;
        g.Line(tip, tip + back + Vector3.UnitX * .09f);
        g.Line(tip, tip + back - Vector3.UnitX * .09f);
    }
    [InspectorLabel("转速", "°/s")]
    [Tooltip("每秒绕 Y 轴旋转的角度。设为 45 时，8 秒转一圈。负值反向。")]
    public float Speed { get; set; } = 45f;
    public override void Update(float deltaSeconds)
        => Transform.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, Speed * deltaSeconds * MathF.PI / 180) * Transform.Rotation;
}

[EditorIcon("Pulse", "M1 10H5L8 3L12 17L15 10H19")]
[InspectorLabel("脉冲")]
[Tooltip("让物体在初始大小附近周期性放大和缩小。")]
public sealed class Pulse : Behaviour
{
    [InspectorLabel("角频率", "rad/s")]
    [Tooltip("控制每秒变化的弧度数。设为 2 时，约 3.14 秒完成一次循环。设为 0 时保持初始值。")]
    public float Speed { get; set; } = 2f;
    [InspectorLabel("振幅比例", "倍")]
    [Tooltip("相对初始大小的缩放幅度。设为 0.15 时，大小在初始值的 85% 到 115% 之间变化。")]
    public float Amplitude { get; set; } = .15f;
    private float time;
    private Vector3 initial;
    public override void Start() => initial = Transform.Scale;
    public override void Update(float deltaSeconds)
    {
        time += deltaSeconds;
        Transform.Scale = initial * MathF.Max(.001f, 1f + Amplitude * MathF.Sin(time * Speed));
    }
}
