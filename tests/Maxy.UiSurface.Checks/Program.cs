using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Maxy.Presentation;
using Maxy.Rendering;
using Maxy.Runtime;

AppBuilder.Configure<Application>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions
    { UseHeadlessDrawing = false }).SetupWithoutStarting();
Application.Current!.Styles.Add(new FluentTheme());
using var gpu = new Renderer();
using var session = new Session();
var host = new Border { Background = Brushes.Black };
var desk = new SurfaceCanvas();
var window = new Window { Width = 400, Height = 300, Content = new Grid { Children = { host, desk } } };
var camera = Matrix4x4.CreateLookAt(new(0,0,4), Vector3.Zero, Vector3.UnitY)
    * Matrix4x4.CreateOrthographic(4,3,.1f,10);
IPointer? input = null;
desk.Connect(host, () => new Rect(host.Bounds.Size), () => camera, () => true, ex => throw ex);
host.PointerPressed += (_, e) =>
{
    var p = e.GetPosition(host);
    input = e.Pointer;
    if (desk.Press(gpu, new((float)p.X / 400, (float)p.Y / 300), camera, session))
        desk.CaptureSlider(input, host);
};
void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    Console.WriteLine("PASS " + name);
}
unsafe void Draw()
{
    desk.Update(gpu, session, ".");
    window.UpdateLayout();
    Dispatcher.UIThread.RunJobs();
    fixed (uint* ptr = new uint[400 * 300])
        gpu.Draw(Array.Empty<Vertex>(), camera, 4, false, 400, 300, (nint)ptr, 1600);
}
try
{
    window.Show();
    Draw();
    var middle = new Point(200,150);
    var right = new Point(385,150);
    var left = new Point(10,150);
    window.MouseDown(middle, MouseButton.Left);
    Check(desk.Dragging && input?.Captured == host, "slider captures pointer");
    window.MouseMove(right, RawInputModifiers.LeftMouseButton);
    Check(session.Slider.Value == 10, "drag beyond right edge");
    Draw();
    window.MouseMove(left, RawInputModifiers.LeftMouseButton);
    Check(session.Slider.Value == 0, "drag after texture refresh");
    window.MouseUp(left, MouseButton.Left);
    window.MouseMove(right);
    Check(!desk.Dragging && session.Slider.Value == 0 && input?.Captured == null, "release stops drag");
    Draw();
    window.MouseDown(middle, MouseButton.Left);
    Check(desk.Dragging && Math.Abs(session.Slider.Value - 5) < .1, "track click");
    input!.Capture(null);
    Check(!desk.Dragging, "capture loss cancels");
    window.MouseUp(middle, MouseButton.Left);
    Draw();
    window.MouseDown(middle, MouseButton.Left);
    Check(desk.Dragging, "recapture");
    session.Surfaces = [];
    Draw();
    Check(!desk.Dragging && input.Captured == null && !gpu.UiVisibleAt(new(.5f)), "removal releases capture");
    window.MouseUp(middle, MouseButton.Left);
}
finally { window.Close(); }

sealed class Session : IPlaySession, IUiSurfaceGroup, IUiSurfaceSource
{
    public string Hud => "";
    public string Hint => "";
    public string? Result => null;
    public void Step(Vector2 input) { }
    public void Dispose() { }
    public UiSurface Surface => new(Matrix4x4.Identity, new(2,1), new(200,100));
    public GameUI.Root SurfaceUI { get; }
    public int SurfaceRevision { get; private set; }
    public GameUI.Slider Slider { get; }
    public IReadOnlyList<IUiSurfaceSource> Surfaces { get; set; }
    public Session()
    {
        Surfaces = [this];
        Slider = new(5, 0, 10, _ => SurfaceRevision++) { Width = 140 };
        SurfaceUI = new(new GameUI.Panel(GameUI.Anchor.Center, Slider) { Margin = 0 });
    }
}
