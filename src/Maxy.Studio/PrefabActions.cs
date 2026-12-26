using Avalonia.Platform.Storage;
using Maxy.Runtime;
using System.Numerics;

namespace Maxy.Studio;

sealed partial class Studio
{
    static readonly FilePickerFileType PrefabType = new("Maxy 预制体") { Patterns = ["*.prefab"] };

    async void SavePrefab()
    {
        if (Locked()) return;
        if (view.Selection.Count != 1 || view.Selected < 0) { Log("请选择一个对象作为预制体根节点。", LogLevel.Warning); return; }
        try
        {
            var root = view.Scene.Items[view.Selected];
            var snapshot = PrefabSnapshot.Capture(view.Scene, root.Id, project.Module);
            var folder = Directory.CreateDirectory(Path.Combine(project.Root, "Prefabs"));
            var invalid = Path.GetInvalidFileNameChars();
            var name = new string(root.Name.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
            using var start = await StorageProvider.TryGetFolderFromPathAsync(folder.FullName);
            using var file = await StorageProvider.SaveFilePickerAsync(new()
            {
                Title = "保存预制体快照（含子对象）", SuggestedStartLocation = start,
                SuggestedFileName = name + ".prefab", DefaultExtension = "prefab",
                FileTypeChoices = [PrefabType], ShowOverwritePrompt = true
            });
            if (file?.TryGetLocalPath() is not string path) return;
            if (!path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("请使用 .prefab 扩展名。");
            snapshot.Save(path);
            refreshFiles?.Invoke();
            Log($"已保存预制体快照（{snapshot.Count} 个对象）  {path}");
        }
        catch (Exception ex) { Log("保存预制体失败  " + ex.Message, LogLevel.Error, ex.ToString()); }
    }

    async void PickPrefab()
    {
        if (Locked()) return;
        try
        {
            var folder = Path.Combine(project.Root, "Prefabs");
            using var start = await StorageProvider.TryGetFolderFromPathAsync(Directory.Exists(folder) ? folder : project.Root);
            var files = await StorageProvider.OpenFilePickerAsync(new()
            {
                Title = "实例化预制体快照", SuggestedStartLocation = start, FileTypeFilter = [PrefabType]
            });
            using var file = files.FirstOrDefault();
            if (file?.TryGetLocalPath() is string path) InstantiatePrefab(path);
        }
        catch (Exception ex) { Log("打开预制体失败  " + ex.Message, LogLevel.Error, ex.ToString()); }
    }

    void InstantiatePrefab(string path)
    {
        if (Locked()) return;
        try
        {
            var snapshot = PrefabSnapshot.Load(path, project.Module);
            var root = snapshot.Root;
            var items = view.Scene.Items;
            // Keep the stored position unless the exact same root position is already taken.
            var occupied = items.Where(n => n.Parent == null).Select(n => n.Translation).ToHashSet();
            var step = Math.Max(1f, project.Module.Prefabs.First(p => p.Kind == root.Kind).Extent * root.Scale);
            var offset = Vector3.Zero;
            for (int i = 1; i <= items.Length && occupied.Contains(root.Translation + offset); i++)
                offset = Vector3.UnitX * step * i;
            var next = snapshot.Instantiate(view.Scene, project.Module, offset);
            if (LocalSnapshot(path) is { } source)
                next.Items[items.Length] = next.Items[items.Length] with { SnapshotSource = source };
            ShowView(false); sceneFolded = false; search.Text = "";
            Edit(next);
            Select([items.Length], false);
            view.FrameSelection();
            Log($"已实例化 {root.Name}（{snapshot.Count} 个对象）  ·  Ctrl+Z 撤销");
        }
        catch (Exception ex) { Log("实例化预制体失败  " + ex.Message, LogLevel.Error, ex.ToString()); }
    }
}
