using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Maxy.Runtime;

namespace Maxy.Studio;

sealed partial class Studio
{
    // Only called by --verify-iteration inside a disposable, freshly generated project.
    async Task VerifyTypedInspector(string dir, Func<Func<bool>, Task> until)
    {
        const string type = "MotionProbe";
        File.WriteAllText(Path.Combine(project.Root, "Code", type + ".cs"), """
            using Maxy.Runtime;
            using System.Numerics;
            public enum Route { Loop, PingPong, Once }
            [InspectorLabel("路径运动")]
            public sealed class MotionProbe : Behaviour
            {
                [InspectorLabel("显示轨迹")] public bool Trace = true;
                [InspectorLabel("循环次数", "次")] public int Cycles { get; set; } = 3;
                [InspectorLabel("路径名称")] public string Caption = "星环";
                [InspectorLabel("播放方式")] public Route Mode { get; set; } = Route.Loop;
                [InspectorLabel("范围")] public Vector2 Range = new(1, 2);
                [InspectorLabel("偏移")] public Vector3 Offset { get; set; } = new(1, 0, 0);
                [InspectorLabel("颜色")] public Vector4 Tint = new(1, .5f, .3f, 1);
                public override void Update(float dt) => Transform.Position = new Vector3(Cycles, 0, 0);
            }
            """);
        RequestScripts(false);
        await until(() => !compiling && !scriptsPending && (failed || Playback.Catalog(project.Module).ContainsKey(type)));
        if (failed) throw new Exception("Typed script compilation failed: " + status.Text);
        var fields = Playback.TypedFields(project.Module, type);
        static void Require(bool test, string message)
        {
            if (!test) throw new Exception("Typed inspector: " + message);
        }
        T Find<T>(string key) where T : Control => inspector.GetVisualDescendants().OfType<T>()
            .Single(c => Equals(c.Tag, type + "." + key));
        void Type(string key, string text)
        {
            var input = Find<TextBox>(key);
            input.Text = text;
            input.RaiseEvent(new FocusChangedEventArgs(InputElement.LostFocusEvent));
        }
        void Menu(string command)
        {
            var button = inspector.GetVisualDescendants().OfType<Button>()
                .Single(b => b.Tag is string name && name.StartsWith("Section.") && name.Contains(type));
            var menu = ((Func<ContextMenu>)button.CommandParameter!)();
            var item = menu.Items.OfType<MenuItem>().Single(i => Equals(i.Header, command));
            Require(item.IsEnabled, command);
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }
        string Read(string name, int index = 0) => view.Scene.Items[index].TypedValue(type, fields[name]);
        Require(fields.Count == 7, "metadata");
        var node = new Node("轨道探针", "Sphere") { Components = new() { [type] = new() } };
        Edit(new Document([node]));
        Select([0], false);
        await Task.Delay(100);
        Type("Cycles", "2^3");
        Type("Cycles", "5/2");
        Type("Caption", " 星环 01 ");
        Type("Offset.Y", "3/2");
        Type("Range.X", "4");
        Type("Tint.W", "0.7");
        Find<ComboBox>("Mode").SelectedIndex = 1;
        var trace = Find<CheckBox>("Trace");
        trace.IsChecked = false;
        trace.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(Read("Cycles") == "8" && Read("Caption") == " 星环 01 " && Read("Offset") == "1,1.5,0" &&
            Read("Mode") == "PingPong" && Read("Trace") == "false" && Read("Range") == "4,2" &&
            Read("Tint") == "1,0.5,0.3,0.7", "control edits");
        Menu("复制组件值");
        Menu("恢复脚本默认值");
        Require(view.Scene.Items[0].TypedComponents.Count == 0 && Read("Cycles") == "3", "reset");
        Menu("粘贴组件值");
        Require(Read("Cycles") == "8" && Read("Trace") == "false", "paste");
        Menu("移除组件");
        Require(view.Scene.Items[0].TypedComponents.Count == 0 && !view.Scene.Items[0].Components.ContainsKey(type), "remove");
        Restore(undo, redo);
        await Task.Delay(180);
        CheckAlignment(this, "typed-inspector");
        using (var shot = new RenderTargetBitmap(new PixelSize((int)Bounds.Width, (int)Bounds.Height)))
        {
            shot.Render(this);
            shot.Save(Path.Combine(dir, "typed-inspector.png"), new PngBitmapEncoderOptions());
        }
        Duplicate();
        Require(!ReferenceEquals(view.Scene.Items[0].TypedComponents[type], view.Scene.Items[1].TypedComponents[type]), "duplicate");
        Type("Cycles", "10");
        var otherTrace = Find<CheckBox>("Trace");
        otherTrace.IsChecked = true;
        otherTrace.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Select([0, 1], false);
        Require(Find<CheckBox>("Trace").IsChecked == null, "mixed boolean");
        Type("Cycles", "+=2");
        Require(Read("Cycles") == "10" && Read("Cycles", 1) == "12", "multi-edit");
        Restore(undo, redo);
        Require(Read("Cycles") == "8" && Read("Cycles", 1) == "10", "multi undo");
        Select([0], false);
        var before = view.Scene;
        ToggleSession();
        Require(view.Game != null, "start");
        Type("Cycles", "3*2");
        view.Game!.Step(System.Numerics.Vector2.Zero);
        Require(Playback.VisualState(view.Scene, view.Game).Scene.Items[0].X == 6, "live setter");
        ToggleSession();
        Require(view.Scene == before && Read("Cycles") == "8", "play isolation");
    }
}
