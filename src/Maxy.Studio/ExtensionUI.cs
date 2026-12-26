using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Maxy.Runtime;
using API = Maxy.Editor;

namespace Maxy.Studio;

sealed partial class Studio
{
    sealed class ExtensionContext(Studio host) : API.EditorContext
    {
        readonly ExtensionSet owner = host.extensions;
        Studio Host
        {
            get
            {
                Dispatcher.UIThread.VerifyAccess();
                if (owner != host.extensions) throw new ObjectDisposedException("编辑器扩展已重新加载");
                return host;
            }
        }
        public override IReadOnlyList<API.ObjectInfo> Objects
        {
            get
            {
                var scene = Host.view.Scene;
                var inactive = scene.InactiveIds();
                return scene.Items.Select(n => new API.ObjectInfo(n.Id, n.Name, n.Kind, n.Parent,
                    !inactive.Contains(n.Id), n.Components.Keys.ToArray())).ToArray();
            }
        }
        public override API.ObjectInfo? Selection => Host.view.Selected >= 0 ? Objects[Host.view.Selected] : null;
        public override bool IsPlaying => Host.view.Game != null;
        int Index(Guid id)
        {
            int i = Array.FindIndex(Host.view.Scene.Items, n => n.Id == id);
            return i >= 0 ? i : throw new InvalidOperationException("对象已移除");
        }
        public override void Log(string message) => Host.Log(message);
        Studio EditHost => Host.renderingExtension
            ? throw new InvalidOperationException("请在按钮或菜单的回调中修改场景")
            : Host;
        public override void Select(Guid id) => EditHost.Select([Index(id)], false);
        public override void FrameSelection() { EditHost.ShowView(false); Host.view.FrameSelection(); }
        public override void ShowWindow<T>() => EditHost.OpenExtensionWindow<T>();
        public override void Repaint() => EditHost.RefreshExtensionWindows();
        public override string Read(Guid id, string component, string field)
        {
            var node = Host.view.Scene.Items[Index(id)];
            var fields = node.Components[component];
            if (Playback.TypedFields(Host.project.Module, component).TryGetValue(field, out var typed))
                return node.TypedValue(component, typed);
            float value = fields.GetValueOrDefault(field, Playback.Catalog(Host.project.Module)[component][field]);
            return value.ToString("R", CultureInfo.InvariantCulture);
        }

        public override void Set(Guid id, string component, string field, string value)
        {
            int i = Index(id);
            var scene = EditHost.view.Scene;
            var node = scene.Items[i];
            string old = Read(id, component, field);
            if (old == value) return;
            if (Playback.TypedFields(Host.project.Module, component).TryGetValue(field, out var typed))
            {
                if (!typed.IsValid(value)) throw new ArgumentException("属性值无效 " + field);
                node = node.WithTypedValue(component, field, value);
            }
            else
            {
                if (!NumericExpression.TryFloat(value, float.Parse(old, CultureInfo.InvariantCulture), out var number))
                    throw new ArgumentException("无效表达式 " + field);
                node = node with { Components = new(node.Components) { [component] = new(node.Components[component]) { [field] = number } } };
            }
            var items = scene.Items.ToArray();
            items[i] = node;
            var next = scene with { Items = items };
            Host.Edit(next);
            if (!ReferenceEquals(Host.view.Scene, next)) throw new InvalidOperationException("组件拒绝修改");
        }
    }

    sealed class ExtensionGui(Studio host, Controls controls, string component, Guid target, Func<bool> current, Action sync)
        : API.InspectorGUI
    {
        public override API.EditorContext Context { get; } = new ExtensionContext(host);
        public override string Component => component;
        public override Guid Target => target;
        public bool DefaultRequested { get; private set; }
        public override void DrawDefaultInspector() => DefaultRequested = true;
        public override void Label(string text)
        {
            var label = Studio.Label(text, Gray, 12);
            label.TextWrapping = TextWrapping.Wrap;
            controls.Add(label);
        }
        public override void Button(string caption, Action clicked)
        {
            var button = Btn(caption, () => { if (current()) host.InvokeExtension(clicked); });
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.Height = 25;
            button.Padding = new Thickness(6, 0);
            button.Tag = "Extension." + caption;
            controls.Add(button);
        }
        public override void Control(Control control) => controls.Add(control);
        public override void SetTooltip(Control control, string title, string explanation, string unit = "")
            => Help(control, title, explanation, unit);
        public override void FloatField(string field, string title)
        {
            var initial = Playback.Catalog(host.project.Module)[component][field];
            var name = Studio.Label(title, Gray, 12);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            var input = host.SelectionNumber([host.view.Selected], current, sync,
                n => n.Components[component].GetValueOrDefault(field, initial),
                (n, value) => n with { Components = new(n.Components)
                    { [component] = new(n.Components[component]) { [field] = value } } }, name, title);
            input.Tag = component + "." + field;
            host.ScriptRow(controls, component, field, name, input, initial);
        }
    }

    bool DrawExtensionInspector(Controls body, string type, Node node, Func<bool> current, Action sync)
    {
        if (!extensions.Inspectors.TryGetValue(type, out var editor)) return true;
        return DrawExtension(body, type, node, current, sync, editor.OnInspectorGUI);
    }

    bool DrawExtensionProperty(Controls body, string type, string field, Node node, Func<bool> current, Action sync)
    {
        if (!extensions.Drawers.TryGetValue((type, field), out var drawer)) return false;
        return !DrawExtension(body, type, node, current, sync, gui => drawer.OnGUI(gui, field));
    }

    bool DrawExtension(Controls body, string type, Node node, Func<bool> current, Action sync, Action<API.InspectorGUI> draw)
    {
        int before = body.Count;
        try
        {
            var gui = new ExtensionGui(this, body, type, node.Id, current, sync);
            renderingExtension = true;
            try { draw(gui); }
            finally { renderingExtension = false; }
            return gui.DefaultRequested;
        }
        catch (Exception e)
        {
            while (body.Count > before) body.RemoveAt(body.Count - 1);
            ExtensionFailure(e);
            return true;
        }
    }

    bool drawingWindows, renderingExtension;
    void RefreshExtensionWindows()
    {
        if (drawingWindows) return;
        drawingWindows = true;
        try { foreach (var window in extensions.Windows.Values.ToArray()) window.Refresh(); }
        finally { drawingWindows = false; }
    }

    void OpenExtensionWindow<T>() where T : API.EditorWindow, new()
    {
        var owner = extensions;
        if (owner.Windows.TryGetValue(typeof(T), out var existing))
        {
            existing.Window.WindowState = WindowState.Normal;
            existing.Window.Activate();
            return;
        }
        var tool = new T();
        var panel = new StackPanel { Margin = new Thickness(14), Spacing = 8 };
        var window = new Window
        {
            Title = tool.Title, Width = tool.Width, Height = tool.Height, MinWidth = 280, MinHeight = 180,
            Background = Ink(PanelColor), FontFamily = FontFamily, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new ScrollViewer { Content = panel }
        };
        void Draw()
        {
            panel.Children.Clear();
            var gui = new ExtensionGui(this, panel.Children, "", Guid.Empty, () => extensions == owner, () => { });
            renderingExtension = true;
            try { tool.OnGUI(gui.Context, gui); }
            catch (Exception e) { gui.Label(e.GetBaseException().Message); ExtensionFailure(e); }
            finally { renderingExtension = false; }
        }
        window.Closed += (_, _) =>
        {
            owner.Windows.Remove(typeof(T));
            InvokeExtension(tool.Dispose);
        };
        owner.Windows.Add(typeof(T), (window, Draw));
        window.Show(this);
        RefreshExtensionWindows();
    }
}
