using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Maxy.Runtime;

namespace Maxy.Studio;

sealed partial class Studio
{
    async Task VerifyNetworkInspector(Action<string> shot, string dir)
    {
        if (!project.Module.SupportsNetworkObjects) return;
        var original = view.Scene;
        int i = Array.FindIndex(original.Items, n => n.Parent == null && CanAddNetwork(original, n));
        if (i < 0) return;
        var selection = view.Selection.ToArray();
        int before = undo.Count;
        var path = Path.Combine(dir, $"network-inspector-{Guid.NewGuid():N}.scene");
        T Find<T>(string tag) where T : Control =>
            inspector.GetVisualDescendants().OfType<T>().Single(c => Equals(c.Tag, tag));
        void Enter(string key, string expression)
        {
            var input = Find<TextBox>("Network." + key);
            input.Text = expression;
            input.RaiseEvent(new FocusChangedEventArgs(InputElement.LostFocusEvent));
        }
        try
        {
            Select([i], false);
            var add = ObjectMenu(true).Items.OfType<MenuItem>().Single(m => Equals(m.Header, "添加组件"));
            add.Items.OfType<MenuItem>().Single(m => Equals(m.Header, NetworkTitle))
                .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Find<ComboBox>("Network.OwnerNumber").SelectedIndex = 2;
            Enter("SyncRate", "3*4");
            Enter("VisibilityRange", "5*5");
            var rigid = Find<CheckBox>("Network.SyncRigidbody");
            rigid.IsChecked = true;
            rigid.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (Find<CheckBox>("Network.SyncAnimator").IsEnabled ||
                Find<CheckBox>("Network.SyncTransform").IsEnabled)
                throw new Exception("Network body constraints not enforced");
            view.Scene.Save(path);
            var loaded = Document.Load(path, project.Module);
            if (loaded.Items[i].Network != new NetworkSettings(SyncRigidbody: true,
                    SyncRate: 12, VisibilityRange: 25, OwnerNumber: 2))
                throw new Exception("Network settings roundtrip failed");
            await Task.Delay(130);
            shot("network-inspector");
            var more = Find<Button>("Section." + NetworkTitle);
            var menu = ((Func<ContextMenu>)more.CommandParameter!)();
            menu.Items.OfType<MenuItem>().Single(m => Equals(m.Header, "移除组件"))
                .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            if (view.Scene.Items[i].Network != null) throw new Exception("Network component removal failed");
        }
        finally
        {
            while (undo.Count > before)
            {
                int count = undo.Count;
                Restore(undo, redo);
                if (undo.Count == count) throw new Exception("Network inspector undo failed");
            }
            redo.Clear();
            Select(selection, false);
            File.Delete(path);
        }
        if (view.Scene != original) throw new Exception("Network inspector changed source scene");
    }
}
