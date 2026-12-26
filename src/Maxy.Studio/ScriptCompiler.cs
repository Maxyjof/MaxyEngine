using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Maxy.Generators;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis.Text;

namespace Maxy.Studio;

internal sealed record ScriptIssue(bool Error, string Message, string Detail, string? File, int Line, int Column);
internal sealed record ScriptBuild(bool Success, bool Changed, string Message)
{
    public ScriptIssue[] Issues { get; init; } = [];
}

/// <summary>One compiler per trusted project. Only the exact stock template takes the in-process path.</summary>
internal sealed class ScriptCompiler(string root, string moduleName = "Sandbox")
{
    static readonly Lazy<XElement> Template = new(() =>
    {
        using var stream = typeof(ScriptCompiler).Assembly.GetManifestResourceStream("Maxy.GameTemplate")
            ?? throw new InvalidDataException("编辑器缺少内置 C# 项目模板，请重新构建 Maxy.Studio。");
        return XElement.Load(stream);
    });

    internal static readonly CSharpParseOptions Parse = new(LanguageVersion.CSharp14, preprocessorSymbols:
        ["TRACE", "RELEASE", "NET", "NET10_0", "NETCOREAPP", "NET5_0_OR_GREATER", "NET6_0_OR_GREATER",
         "NET7_0_OR_GREATER", "NET8_0_OR_GREATER", "NET9_0_OR_GREATER", "NET10_0_OR_GREATER",
         "NETCOREAPP1_0_OR_GREATER", "NETCOREAPP1_1_OR_GREATER", "NETCOREAPP2_0_OR_GREATER",
         "NETCOREAPP2_1_OR_GREATER", "NETCOREAPP2_2_OR_GREATER", "NETCOREAPP3_0_OR_GREATER", "NETCOREAPP3_1_OR_GREATER"]);
    internal const string Usings = """
        global using global::System;
        global using global::System.Collections.Generic;
        global using global::System.IO;
        global using global::System.Linq;
        global using global::System.Net.Http;
        global using global::System.Threading;
        global using global::System.Threading.Tasks;
        """;

    // Match the SDK reference surface, not the editor's runtime implementation assemblies.
    internal static readonly Lazy<MetadataReference[]?> Framework = new(() =>
    {
        foreach (var home in new[] { Environment.GetEnvironmentVariable("DOTNET_ROOT"),
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet") })
        {
            if (string.IsNullOrEmpty(home)) continue;
            var packs = Path.Combine(home, "packs", "Microsoft.NETCore.App.Ref");
            if (!Directory.Exists(packs)) continue;
            var refs = Directory.EnumerateDirectories(packs, "10.0.*")
                .Where(path => Version.TryParse(Path.GetFileName(path), out _))
                .OrderByDescending(path => Version.Parse(Path.GetFileName(path)))
                .Select(path => Path.Combine(path, "ref", "net10.0")).FirstOrDefault(Directory.Exists);
            if (refs != null)
                return Directory.GetFiles(refs, "*.dll").Select(path => MetadataReference.CreateFromFile(path)).ToArray();
        }
        return null;
    });

    readonly string code = Path.GetFullPath(Path.Combine(root, "Code"));
    readonly string destination = Path.GetFullPath(Path.Combine(root, "Bin", moduleName + ".dll"));
    readonly SemaphoreSlim gate = new(1, 1);
    CSharpCompilation? compilation;
    GeneratorDriver? driver;
    (string Path, long Stamp)[] sdk = [];
    ScriptBuild? cached;
    long installedStamp = Stamp(Path.GetFullPath(Path.Combine(root, "Bin", moduleName + ".dll")));
    string Project => Path.Combine(code, "Game.csproj");
    public bool Available => File.Exists(Project);

    public async Task<ScriptBuild> CompileAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await Task.Run(() => Compile(cancellationToken), cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { return new(false, false, "脚本编译失败：" + ex.Message); }
        finally { gate.Release(); }
    }

    bool IsTemplate()
    {
        if (moduleName != "Sandbox" || !XNode.DeepEquals(Template.Value, XElement.Load(Project))) return false;
        for (var dir = new DirectoryInfo(code); dir != null; dir = dir.Parent)
            foreach (var name in new[] { "Directory.Build.props", "Directory.Build.targets", "global.json" })
                if (File.Exists(Path.Combine(dir.FullName, name))) return false;
        return !File.Exists(Project + ".user") && Framework.Value != null;
    }

    static IEnumerable<string> Inputs(string directory)
    {
        foreach (var file in Directory.EnumerateFiles(directory)) yield return file;
        foreach (var dir in new DirectoryInfo(directory).EnumerateDirectories())
        {
            if (dir.Name.StartsWith('.') || dir.Name.Equals("bin", StringComparison.OrdinalIgnoreCase) ||
                dir.Name.Equals("obj", StringComparison.OrdinalIgnoreCase) ||
                dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
            foreach (var file in Inputs(dir.FullName)) yield return file;
        }
    }

    static long Stamp(string path) => File.GetLastWriteTimeUtc(path).Ticks;

    // The file watcher reports saves, not text edits. Recover a contiguous change so Roslyn
    // can reuse unaffected syntax nodes within the edited file as well as other syntax trees.
    static SourceText Diff(SourceText before, SourceText after)
    {
        int start = 0, end = 0, length = Math.Min(before.Length, after.Length);
        while (start < length && before[start] == after[start]) start++;
        while (end < length - start && before[before.Length - end - 1] == after[after.Length - end - 1]) end++;
        var span = TextSpan.FromBounds(start, before.Length - end);
        var replacement = after.ToString(TextSpan.FromBounds(start, after.Length - end));
        return before.WithChanges(new TextChange(span, replacement));
    }

    async Task<ScriptBuild> Compile(CancellationToken token)
    {
        if (!Available) return new(false, false, "找不到 Code/Game.csproj");
        if (moduleName != Path.GetFileName(moduleName) || string.IsNullOrWhiteSpace(moduleName))
            throw new InvalidDataException("无效模块名称");
        var files = Inputs(code).Order(StringComparer.Ordinal).ToArray();
        if (!IsTemplate() || files.Any(path => Path.GetExtension(path).ToLowerInvariant() is ".resx" or ".editorconfig" or ".globalconfig"))
        {
            cached = null;
            return await BuildProject(token).ConfigureAwait(false);
        }

        var refs = Template.Value.Descendants("Reference").Select(item =>
        {
            var path = Path.Combine(code, item.Attribute("HintPath")!.Value);
            return (Path: path, Stamp: Stamp(path));
        }).ToArray();
        if (compilation == null || !refs.SequenceEqual(sdk))
        {
            var references = Framework.Value!.Concat(refs.Select(item =>
                MetadataReference.CreateFromImage(File.ReadAllBytes(item.Path), filePath: item.Path)));
            compilation = CSharpCompilation.Create(moduleName, [CSharpSyntaxTree.ParseText(Usings, Parse, encoding: Encoding.UTF8)],
                references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, deterministic: true,
                    optimizationLevel: OptimizationLevel.Release, nullableContextOptions: NullableContextOptions.Enable));
            driver = CSharpGeneratorDriver.Create([new BehaviourGenerator().AsSourceGenerator(), new ReplicationGenerator().AsSourceGenerator(), new UiBindingGenerator().AsSourceGenerator()], parseOptions: Parse);
            sdk = refs;
            cached = null;
        }

        // Stage syntax updates locally. Cancellation must never leave the cache half updated.
        var next = compilation;
        var old = next.SyntaxTrees.Where(tree => tree.FilePath.Length != 0).ToDictionary(tree => tree.FilePath);
        foreach (var file in files.Where(path => path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)))
        {
            token.ThrowIfCancellationRequested();
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var text = SourceText.From(stream, Encoding.UTF8);
            if (!old.Remove(file, out var tree))
                next = next.AddSyntaxTrees(CSharpSyntaxTree.ParseText(text, Parse, file, token));
            else if (!tree.GetText(token).ContentEquals(text))
                next = next.ReplaceSyntaxTree(tree, tree.WithChangedText(Diff(tree.GetText(token), text)));
        }
        if (old.Count > 0) next = next.RemoveSyntaxTrees(old.Values);
        if (next == compilation && cached != null && (!cached.Success || installedStamp == Stamp(destination)))
            return cached with { Changed = false };

        cached = null;
        compilation = next;
        driver = driver!.RunGeneratorsAndUpdateCompilation(next, out var generated, out var diagnostics, token);
        using var dll = new MemoryStream();
        var result = generated.Emit(dll, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.Embedded),
            cancellationToken: token);
        var issues = diagnostics.Concat(result.Diagnostics)
            .Where(d => !d.IsSuppressed && d.Severity is DiagnosticSeverity.Error or DiagnosticSeverity.Warning)
            .OrderBy(d => d.Severity)
            .Select(d =>
            {
                var location = d.Location.GetLineSpan();
                var detail = d.Location.SourceTree is { } tree && location.IsValid
                    ? tree.GetText(token).Lines[location.StartLinePosition.Line].ToString().Trim()
                    : d.ToString();
                return Issue(d.Severity == DiagnosticSeverity.Error, $"{d.Id}: {d.GetMessage()}", detail,
                    location.Path, location.StartLinePosition.Line + 1, location.StartLinePosition.Character + 1);
            }).ToArray();
        if (!result.Success || diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error))
            return cached = new(false, false, "脚本编译失败") { Issues = issues };
        return cached = Install(dll.ToArray(), "脚本编译完成", token) with { Issues = issues };
    }

    ScriptIssue Issue(bool error, string message, string detail, string? path, int line, int column)
    {
        if (!string.IsNullOrWhiteSpace(path))
        {
            var file = Path.GetFullPath(path, code);
            if (File.Exists(file))
            {
                string at = line <= 0 ? "" : column <= 0 ? $"({line})" : $"({line},{column})";
                return new(error, $"{Path.GetFileName(file)}{at}  {message}", detail, file, line, column);
            }
        }
        return new(error, message, detail, null, 0, 0);
    }

    // The fallback compiler also emits project-level NuGet and SDK diagnostics without a source span.
    static readonly Regex Severity = new(@"(?:^|:)\s*(?<kind>warning|error|警告|错误)\s*(?<id>[\w.-]*)\s*[:：]\s*",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    static readonly Regex Position = new(@"\((\d+)(?:,(\d+))?(?:,\d+,\d+)?\)$", RegexOptions.NonBacktracking);
    internal IEnumerable<ScriptIssue> BuildIssues(string output)
    {
        foreach (var raw in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string text = raw.Trim();
            var level = Severity.Match(text);
            if (!level.Success) continue;
            var source = text[..level.Index].Trim();
            var position = Position.Match(source);
            int.TryParse(position.Groups[1].Value, out var line);
            int.TryParse(position.Groups[2].Value, out var column);
            if (position.Success) source = source[..position.Index];
            var error = level.Groups["kind"].Value.ToLowerInvariant() is "error" or "错误";
            var id = level.Groups["id"].Value;
            string message = text[(level.Index + level.Length)..];
            int suffix = message.LastIndexOf(" [", StringComparison.Ordinal);
            if (suffix > 0 && message.EndsWith(".csproj]", StringComparison.OrdinalIgnoreCase)) message = message[..suffix];
            yield return Issue(error, id.Length == 0 ? message : $"{id}: {message}", text, source, line, column);
        }
    }

    byte[]? previous;
    public void AcceptInstall() => previous = null;
    public void RejectInstall()
    {
        cached = null;
        if (previous != null && Stamp(destination) == installedStamp)
            Install(previous, "", CancellationToken.None);
        previous = null;
    }

    ScriptBuild Install(byte[] bytes, string message, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        if (File.Exists(destination) && File.ReadAllBytes(destination).AsSpan().SequenceEqual(bytes))
        {
            // Rider may have already installed identical bytes after our last successful load.
            long current = Stamp(destination);
            bool replacedExternally = current != installedStamp;
            installedStamp = current;
            return new(true, replacedExternally, message);
        }
        if (previous == null && File.Exists(destination)) previous = File.ReadAllBytes(destination);
        string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, bytes);
            token.ThrowIfCancellationRequested();
            File.Move(temporary, destination, true);
            installedStamp = Stamp(destination);
            return new(true, true, message);
        }
        finally { File.Delete(temporary); }
    }

    async Task<ScriptBuild> BuildProject(CancellationToken token)
    {
        var staging = Directory.CreateTempSubdirectory("Maxy-build-");
        try
        {
            var start = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = code, CreateNoWindow = true, UseShellExecute = false,
                RedirectStandardOutput = true, RedirectStandardError = true,
                ArgumentList = { "build", Project, "-c", "Release", "--nologo", "-v:q", "--tl:off", "-clp:NoSummary;ForceNoAlign",
                    "-p:MaxyStagedBuild=true", "-o", staging.FullName }
            };
            using var process = Process.Start(start)!;
            var output = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.ReadToEndAsync();
            try { await process.WaitForExitAsync(token).ConfigureAwait(false); }
            catch (OperationCanceledException)
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync().ConfigureAwait(false);
                throw;
            }
            var log = (await output + Environment.NewLine + await errors).Trim();
            var issues = BuildIssues(log).Distinct().OrderBy(i => i.Error).ToArray();
            if (process.ExitCode != 0) return new(false, false, log) { Issues = issues };
            var file = Path.Combine(staging.FullName, moduleName + ".dll");
            if (!File.Exists(file)) return new(false, false, $"请检查程序集名称，未生成 {moduleName}.dll");
            return Install(File.ReadAllBytes(file), "dotnet build 编译完成", token) with { Issues = issues };
        }
        finally
        {
            try { staging.Delete(recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
