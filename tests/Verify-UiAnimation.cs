#:project ../src/Maxy.Runtime/Maxy.Runtime.csproj
#:property PublishAot=false
using Maxy.Runtime;

// dotnet run -c Release --file tests/Verify-UiAnimation.cs --artifacts-path work/ui-animation
static void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    Console.WriteLine("PASS " + name);
}
static void Reject(Action action, string name)
{
    try { action(); }
    catch (ArgumentException) { Console.WriteLine("PASS rejected " + name); return; }
    throw new Exception("Accepted " + name);
}

var keys = new UiKey[] { new(0, 100, 20, UiEase.Linear), new(.5, 0, 0) };
var slide = new UiClip("enter", keys, next: "idle");
var idle = new UiClip("idle", [new(0, 0, 0), new(.5, 0, -8), new(1, 0, 0)], loop: true);
var hold = new UiClip("close", [new(0, 10, 10, UiEase.Hold), new(.25, 10, 20), new(.5, 100, 20)]);
var panel = new GameUI.Panel(GameUI.Anchor.Center, new GameUI.Label("Guide"));
var animator = new UiAnimator(panel, slide, idle, hold);
Check(!animator.IsPlaying && animator.State == null, "initial state");
Check(hold.Sample(-1) == (10,10) && hold.Sample(100) == (100,20), "sample endpoints");
Check(hold.Sample(.249) == (10,10) && hold.Sample(.25) == (10,20), "hold and exact key");
Check(idle.Sample(.125) == (0,-1.25), "smooth curve");
animator.Play("enter");
keys[0] = new(0, 99, 99);
Check(panel.X == 100 && slide.Sample(0).X == 100, "first pose and immutable source");
animator.Tick(.125);
Check(panel.X == 75 && panel.Y == 15, "linear interpolation");
animator.Tick(.625);
Check(panel.Y == -4 && animator.State == "idle", "automatic transition carries time");
animator.Tick(1000000.25);
Check(panel.Y == -8, "large loop advance");
animator.Play("close", .5);
Check(panel.Y == -8 && panel.X == 0, "blend starts without jump");
animator.Tick(.25);
Check(panel.X == 5 && panel.Y == 1, "blend midpoint");
animator.Play("enter", .25);
Check(panel.X == 5 && panel.Y == 1, "interrupt from displayed position");
animator.Tick(.5);
Check(panel.X == 50 && panel.Y == 10, "blend carries remaining time");
animator.Stop();
animator.Tick(2);
Check(!animator.IsPlaying && panel.X == 50 && panel.Y == 10, "stop holds pose");
animator.Play("close");
animator.Tick(.5);
Check(!animator.IsPlaying && panel.X == 100 && panel.Y == 20, "terminal pose");
animator.Play("enter");
animator.Tick(.5);
Check(animator.State == "idle" && panel.Y == 0, "exact transition boundary");
animator.Tick(1);
Check(animator.IsPlaying && panel.Y == 0, "wrap boundary");
var other = new GameUI.Panel(GameUI.Anchor.TopLeft, new GameUI.Label("Tag"))
    { WorldTarget = Guid.NewGuid(), WorldHeight = 1.75, Visible = false };
var second = new UiAnimator(other, idle);
second.Play("idle");
second.Tick(.5);
Check(other.Y == -8 && panel.Y == 0 && other.WorldHeight == 1.75 && !other.Visible,
    "shared clip, independent offsets, visibility and world height");
Reject(() => animator.Play("missing"), "unknown state");
Reject(() => animator.Play("close", double.PositiveInfinity), "infinite blend");
Reject(() => animator.Tick(double.NaN), "invalid delta");
Reject(() => animator.Tick(-1), "negative delta");
Check(animator.State == "idle", "rejected commands preserve active state");
Reject(() => new UiAnimator(panel, slide), "missing next clip");
Reject(() => new UiAnimator(panel, idle, idle), "duplicate states");
Reject(() => new UiClip("bad", [new(0,0,0), new(0,1,0)]), "duplicate times");
Reject(() => new UiClip("bad", [new(1,0,0), new(2,1,0)]), "missing zero");
Reject(() => new UiClip("bad", [new(0,0,0), new(2,double.NaN,0)]), "NaN position");
Reject(() => new UiClip("bad", keys, loop: true, next: "idle"), "conflicting transitions");
Reject(() => new UiAnimator(panel, new UiClip("a", keys, next: "b"), new UiClip("b", keys, next: "a")), "cycle");
