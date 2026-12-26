using System.Diagnostics;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Maxy.Runtime;

namespace Maxy.Studio;

sealed partial class Studio
{
    readonly CancellationTokenSource scriptLifetime = new();
    readonly DispatcherTimer debounce = new() { Interval = TimeSpan.FromMilliseconds(90) };
    ScriptCompiler? compiler;
    FileSystemWatcher? watcher;
    bool scriptsPending, compiling, playRequested, reloadNeeded, failed;
    Action? refreshFiles, showErrors;

    void StartScripts()
    {
        if (!HasCodeProject || Program.Args.Contains("--verify")) return;
        try
        {
            compiler = new ScriptCompiler(project.Root, project.ModuleName);
            debounce.Tick += (_, _) => RequestScripts(false);
            watcher = new FileSystemWatcher(Path.GetDirectoryName(RiderProject)!) { IncludeSubdirectories = true };
            watcher.Changed += Changed;
            watcher.Created += Changed;
            watcher.Deleted += Changed;
            watcher.Renamed += (_, e) => { Changed(null, e); if (IsSource(e.OldName)) Dispatcher.UIThread.Post(Dirty); };
            watcher.Error += (_, _) => Dispatcher.UIThread.Post(Dirty);
            watcher.EnableRaisingEvents = true;
            Activated += (_, _) => { if (view.Game == null) Dirty(); };
            RequestScripts(false);
        }
        catch (Exception ex) { Log("脚本监视失败  " + ex.Message); }
    }

    static bool IsSource(string? name) => name != null &&
        !name.Split(Path.DirectorySeparatorChar).Any(x => x is "bin" or "obj" or ".idea" or ".git") &&
        (Path.GetExtension(name).ToLowerInvariant() is ".cs" or ".csproj" or ".props" or ".targets" or ".dll");

    void Changed(object? sender, FileSystemEventArgs e)
    {
        if (IsSource(e.Name)) Dispatcher.UIThread.Post(Dirty);
    }

    void Dirty()
    {
        if (scriptLifetime.IsCancellationRequested) return;
        scriptsPending = true;
        debounce.Stop();
        if (view.Game == null) debounce.Start();
    }

    void StopScripts()
    {
        debounce.Stop();
        watcher?.Dispose();
        scriptLifetime.Cancel();
    }

    // One writer. A save during compilation invalidates that pass before a queued F5 can start.
    async void RequestScripts(bool playNow)
    {
        debounce.Stop();
        if (compiler == null || scriptLifetime.IsCancellationRequested) return;
        playRequested |= playNow;
        scriptsPending = true;
        if (view.Game != null) { Log("停止试玩后更新脚本"); return; }
        if (compiling) return;
        compiling = true;
        try
        {
            do
            {
                debounce.Stop();
                scriptsPending = false;
                var elapsed = Stopwatch.StartNew();
                var result = await compiler.CompileAsync(scriptLifetime.Token);
                if (scriptLifetime.IsCancellationRequested) return;
                reloadNeeded |= result.Changed && result.Success;
                if (scriptsPending) continue;
                if (!result.Success)
                {
                    failed = true;
                    foreach (var line in result.Message.Split('\n', StringSplitOptions.RemoveEmptyEntries).Take(30))
                        Log(line.TrimEnd());
                    showErrors?.Invoke();
                    return;
                }
                if (reloadNeeded)
                {
                    try { ReplaceScripts(); }
                    catch { compiler.RejectInstall(); throw; }
                    compiler.AcceptInstall();
                    reloadNeeded = false;
                    Log($"脚本已更新   ·   {elapsed.Elapsed.TotalMilliseconds:F0} ms   ·   {result.Message}");
                }
                else if (failed) Log("脚本检查通过");
                failed = false;
            } while (scriptsPending);
            if (playRequested) ToggleSession();
        }
        catch (Exception ex)
        {
            if (!scriptLifetime.IsCancellationRequested)
            {
                failed = true;
                Log("脚本更新失败，已保留当前场景   " + ex.GetBaseException().Message);
                showErrors?.Invoke();
            }
        }
        finally { stepRequested = compiling = playRequested = false; }
    }

    void ReplaceScripts()
    {
        var old = project;
        var candidate = GameProject.Open(old.Manifest);
        try
        {
            candidate.Module.Validate(view.Scene);
            Playback.ValidateComponents(candidate.Module, view.Scene);
            _ = Playback.Catalog(candidate.Module);
            _ = candidate.Module.Prefabs.ToDictionary(p => p.Kind);
            project = candidate;
            var menu = MainMenu();
            var changed = assetPreviews.Keys.Where(k => !view.SamePreview(candidate.Module, k)).ToArray();
            view.ReplaceModule(candidate.Module);
            second?.ReplaceModule(candidate.Module);
            menuHost.Child = menu;
            foreach (var kind in changed)
                if (assetPreviews.Remove(kind, out var bitmap)) bitmap.Dispose();
            refreshFiles?.Invoke();
            Refresh();
        }
        catch
        {
            project = old;
            view.ReplaceModule(old.Module);
            second?.ReplaceModule(old.Module);
            menuHost.Child = MainMenu();
            candidate.Dispose();
            throw;
        }
        try { old.Dispose(); } catch (Exception ex) { Log("旧模块释放失败  " + ex.Message); }
    }

    void LinkDiagnostic(Control line, string message)
    {
        var match = Regex.Match(message, @"^(.+?\.cs)\((\d+),\d+\):", RegexOptions.IgnoreCase);
        if (!match.Success || !int.TryParse(match.Groups[2].Value, out var number)) return;
        var path = match.Groups[1].Value;
        if (!File.Exists(path)) return;
        line.Cursor = new Cursor(StandardCursorType.Hand);
        ToolTip.SetTip(line, "双击在 Rider 中定位");
        line.DoubleTapped += (_, _) => OpenSource(path, number);
    }
}
