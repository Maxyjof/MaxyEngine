using System.Numerics;
using Maxy.Runtime;

namespace Sandbox;

[InspectorLabel("浮动")]
public sealed class Bob : Behaviour
{
    [InspectorLabel("角频率", "rad/s")]
    public float Speed { get; set; } = 2f;
    [InspectorLabel("振幅", "m")]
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

[InspectorLabel("自转")]
public sealed class Spin : Behaviour
{
    [InspectorLabel("转速", "°/s")]
    public float Speed { get; set; } = 45f;
    public override void Update(float deltaSeconds)
        => Transform.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, Speed * deltaSeconds * MathF.PI / 180) * Transform.Rotation;
}

[InspectorLabel("脉冲")]
public sealed class Pulse : Behaviour
{
    [InspectorLabel("角频率", "rad/s")]
    public float Speed { get; set; } = 2f;
    [InspectorLabel("振幅比例", "倍")]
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
