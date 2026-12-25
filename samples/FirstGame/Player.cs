using Maxy;

sealed class Player : Component
{
    public float Speed { get; set; } = 3;
    public float PositionX { get; private set; }

    public override void Start() => PositionX = 1;

    public override void Update(float deltaSeconds)
        => PositionX += Speed * deltaSeconds;
}
