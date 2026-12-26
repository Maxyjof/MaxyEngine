using Avalonia.Controls;
using Maxy.Runtime;

namespace Maxy.Studio;

sealed partial class Studio
{
    sealed partial class LayoutEditor
    {
        readonly record struct Snapshot(UiDocument Full, string? Template, string? Selected);
        readonly Button templates;
        string? editing;

        string DocumentTitle => (editing == null ? activeFile : $"共享模板  /  {editing}") +
            (Dirty ? "    •    未保存" : "");

        UiDocument ActiveDocument() => editing == null ? full :
            new UiDocument { Panels = [full.Templates.Single(t => t.Id == editing)], Styles = full.Styles };

        UiDocument ApplyDocument(UiDocument next)
        {
            if (editing == null) return next;
            if (next.Panels.Length != 1 || next.Panels[0].Id != editing)
                throw new InvalidDataException("共享模板只有一个根面板，根 ID 用于引用，不能修改。请在面板内添加控件。");
            return full with { Styles = next.Styles, Templates = full.Templates.Select(t => t.Id == editing ? next.Panels[0] : t).ToArray() };
        }

        internal async Task VerifyTemplateView(Action<string> shot)
        {
            SwitchTemplate("card");
            Select("heal");
            await Task.Delay(200);
            shot("templates-source");
            SwitchTemplate(null);
            await Task.Delay(160);
        }

        void SwitchTemplate(string? id)
        {
            stage.Focus();
            var previous = editing;
            editing = id;
            document = ActiveDocument();
            selected = document.Panels.FirstOrDefault(p => p.TemplateId == previous)?.Id ?? document.Panels.FirstOrDefault()?.Id;
            collapsed.Clear();
            Refresh();
            if (id != null) Notify("子控件由所有实例共享。根面板参数用于新实例，已有实例保留自身设置。");
        }

        void MakeTemplate(UiNode panel)
        {
            var definition = panel with { WorldTarget = null, WorldHeight = 0, X = 0, Y = 0 };
            var instance = panel with { Children = [], TemplateId = panel.Id };
            Change(document with
            {
                Templates = [..document.Templates, definition],
                Panels = document.Panels.Select(p => p == panel ? instance : p).ToArray()
            }, panel.Id);
            if (Current()?.Node.TemplateId != null)
                Notify($"已关联模板 {panel.Id}。脚本访问子项请使用 {panel.Id}/控件ID。Ctrl+Z 可撤销。");
        }

        void AddInstance(UiNode source)
        {
            var ids = Entries().Select(e => e.Node.Id).ToHashSet();
            var prefix = source.Id[..Math.Min(110, source.Id.Length)];
            int count = 1;
            while (ids.Contains($"{prefix}_{count}")) count++;
            var instance = source with
            {
                Id = $"{prefix}_{count}", Name = $"{source.Name} {count}", TemplateId = source.Id,
                Children = [], X = source.X + 16, Y = source.Y + 16
            };
            Change(document with { Panels = [..document.Panels, instance] }, instance.Id);
        }

        void TemplateMenu()
        {
            stage.Focus();
            if (editing != null) { SwitchTemplate(null); return; }
            var menu = new ContextMenu();
            void Option(string label, Action action, bool enabled = true)
            {
                var item = new MenuItem { Header = label, IsEnabled = enabled };
                item.Click += (_, _) => action();
                menu.Items.Add(item);
            }
            var panel = Current()?.Panel;
            if (panel?.TemplateId is { } linked)
                Option($"编辑共享内容    {linked}", () => SwitchTemplate(linked));
            else
                Option("将所选面板转为模板", () => MakeTemplate(panel!),
                    panel != null && !full.Templates.Any(t => t.Id == panel.Id));
            foreach (var template in full.Templates)
            {
                var count = full.Panels.Count(p => p.TemplateId == template.Id);
                menu.Items.Add(new Separator());
                Option($"添加实例    {template.Name}  ·  {template.Id}", () => AddInstance(template));
                Option($"编辑模板    {template.Id}    ({count} 个布局实例)", () => SwitchTemplate(template.Id));
                if (count == 0)
                    Option($"删除模板    {template.Id}", () =>
                        Change(document with { Templates = document.Templates.Where(t => t != template).ToArray() }, selected));
            }
            menu.Open(templates);
        }
    }
}
