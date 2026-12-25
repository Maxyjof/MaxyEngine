namespace Maxy;

public abstract class Component
{
    internal World? Owner { get; set; }
    public virtual void Start() { }
    public virtual void Update(float deltaSeconds) { }
}
