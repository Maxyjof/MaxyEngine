using System.Diagnostics;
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
    ScriptIssue[] lastIssues = [];

    void PublishDiagnostics(ScriptBuild result)
    {
        // A window activation or F5 can check unchanged sources again. Keep the real occurrence count.
        if (result.Issues.Length > 0 && (!result.Issues.SequenceEqual(lastIssues) ||
            !entries.Any(e => e.File == result.Issues[^1].File && e.Message == result.Issues[^1].Message)))
        {
            foreach (var issue in result.Issues)
                Log(issue.Message, issue.Error ? LogLevel.Error : LogLevel.Warning, issue.Detail,
                    issue.File, issue.Line, issue.Column);
        }
        lastIssues = result.Issues;
        if (!result.Success && !result.Issues.Any(i => i.Error))
            Log(result.Message.Split('\n')[0].TrimEnd(), LogLevel.Error, result.Message);
    }

    void StartScripts()
    {
        if (!HasCodeProject || (Program.Args.Contains("--verify") && !Program.Args.Contains("--verify-scripted"))) return;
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
        catch (Exception ex) { Log("脚本监视失败  " + ex.Message, LogLevel.Error, ex.ToString()); }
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
        StopExtensions();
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
                PublishDiagnostics(result);
                if (!result.Success)
                {
                    failed = true;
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
            if (extensionLoad == null && Directory.Exists(Path.Combine(project.Root, "Editor"))) ReloadExtensions();
            if (playRequested) ToggleSession();
        }
        catch (Exception ex)
        {
            if (!scriptLifetime.IsCancellationRequested)
            {
                failed = true;
                Log("脚本更新失败，已保留当前场景   " + ex.GetBaseException().Message, LogLevel.Error, ex.ToString());
                showErrors?.Invoke();
            }
        }
        finally { stepRequested = compiling = playRequested = false; }
    }

    void ReplaceScripts()
    {
        var old = project;
        var candidate = GameProject.Open(old.Manifest);
        var priorExtensions = extensions;
        try
        {
            candidate.Module.Validate(view.Scene);
            Playback.ValidateComponents(candidate.Module, view.Scene);
            _ = Playback.Catalog(candidate.Module);
            _ = candidate.Module.Prefabs.ToDictionary(p => p.Kind);
            extensions = new();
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
            extensions = priorExtensions;
            view.ReplaceModule(old.Module);
            second?.ReplaceModule(old.Module);
            menuHost.Child = MainMenu();
            candidate.Dispose();
            throw;
        }
        priorExtensions.Dispose();
        StopExtensions();
        UpdateExtensions();
        try { old.Dispose(); } catch (Exception ex) { Log("旧模块释放失败  " + ex.Message, LogLevel.Warning, ex.ToString()); }
    }
}
