using Maxy.Runtime;

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
    Console.WriteLine("PASS " + message);
}

var root = new GameUI.Root(new GameUI.Panel(GameUI.Anchor.Center, new GameUI.Column(
    new GameUI.Progress(0, 100) { Id = "visitor/hp" },
    new GameUI.Label("Ada") { Id = "visitor/class" },
    new GameUI.Button("Heal", () => { }) { Id = "visitor/heal" },
    new GameUI.Label("Ben") { Id = "ally/class" },
    new GameUI.Progress(0, 100) { Id = "ally/hp" },
    new GameUI.Progress(0, 100) { Id = "wrong/hp" },
    new GameUI.Button("Wrong type", () => { }) { Id = "wrong/class" })));
var view = new Module.Card();
view.BindUI(root, "visitor");
Check(view.Name == "Ada" && view.CanHeal, "nested partial, keyword member, private setter and optional binding");
view.Health.Value = 63;
Check(root.Find<GameUI.Progress>("visitor/hp")?.Value == 63, "typed field holds live control");
try
{
    view.BindUI(root, "wrong");
    throw new Exception("Missing required control accepted");
}
catch (InvalidOperationException e) when (e.Message.Contains("wrong/class") && e.Message.Contains("Label"))
{
    Check(view.Health.Value == 63 && view.Name == "Ada", "failed lookup keeps previous bindings");
}
view.BindUI(root, "ally");
Check(view.Name == "Ben" && !view.CanHeal && view.Health.Value == 0, "rebind clears optional references");

public sealed partial class Module
{
    public sealed partial class Card
    {
        [BindUI("hp")] public GameUI.Progress Health = null!;
        [BindUI] private GameUI.Label @class = null!;
        public string Name => @class.Text;
    }

    public sealed partial class Card
    {
        [BindUI("heal")] public GameUI.Button? Heal { get; private set; }
        public bool CanHeal => Heal != null;
    }
}

#if INVALID_UI
public class InvalidClass { [BindUI] public GameUI.Label Name = null!; }
public partial class InvalidField { [BindUI] public int Count; }
public partial class InvalidId { [BindUI(" ")] public GameUI.Label Title = null!; }
public partial class Conflict { [BindUI] public GameUI.Label Message = null!; public void BindUI() { } }
#endif
