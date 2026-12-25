using Maxy.Runtime;
namespace Sandbox;

// The gallery explicitly roots its three example scripts. Blank projects use their own scripts.
public sealed partial class GameModule : IBehaviourProvider
{
    public void Register(BehaviourRegistry registry)
    {
        registry.Add("Spin", "自转", static () => new Spin(),
            new BehaviourField<Spin>("Speed", "转速", "°/s", 45f, static (c, v) => c.Speed = v));
        registry.Add("Bob", "浮动", static () => new Bob(),
            new BehaviourField<Bob>("Speed", "角频率", "rad/s", 2f, static (c, v) => c.Speed = v),
            new BehaviourField<Bob>("Amplitude", "振幅", "m", .25f, static (c, v) => c.Amplitude = v));
        registry.Add("Pulse", "脉冲", static () => new Pulse(),
            new BehaviourField<Pulse>("Speed", "角频率", "rad/s", 2f, static (c, v) => c.Speed = v),
            new BehaviourField<Pulse>("Amplitude", "振幅比例", "倍", .15f, static (c, v) => c.Amplitude = v));
    }
}
