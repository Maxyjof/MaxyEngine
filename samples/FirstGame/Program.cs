using Maxy;

var world = new World();
var player = new Player();
world.Add(player);

for (var frame = 0; frame < 60; frame++)
    world.Tick(1f / 60);

Console.WriteLine(FormattableString.Invariant($"Maxy | 60 ticks | X = {player.PositionX:F2}"));
return MathF.Abs(player.PositionX - 4) < 0.0001f ? 0 : 1;
