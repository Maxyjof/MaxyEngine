using System.Reflection;
using System.Reflection.Metadata;
using System.Runtime.Loader;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis.Text;

namespace Maxy.Studio;

internal sealed class ExtensionCompileException(ScriptIssue[] issues)
    : Exception("编辑器扩展编译失败  " + issues.FirstOrDefault(i => i.Error)?.Message)
{
    public ScriptIssue[] Issues { get; } = issues;
}

/// <summary>Trusted project editor sources have their own unloadable context. No editor code enters Bin.</summary>
internal sealed class ExtensionCompiler : IDisposable
{
    // Never load a second copy of the game. typeof(MyBehaviour) must equal the runtime type.
    // Host APIs (including Avalonia) resolve from the default context.
    sealed class ExtensionContext(Assembly game) : AssemblyLoadContext(isCollectible: true)
    {
        protected override Assembly? Load(AssemblyName name) =>
            AssemblyName.ReferenceMatchesDefinition(name, game.GetName()) ? game : null;
    }

    ExtensionContext? context;
    public Assembly? Assembly { get; private set; }
    public ScriptIssue[] Issues { get; private init; } = [];

    public void Dispose()
    {
        Assembly = null;
        Interlocked.Exchange(ref context, null)?.Unload();
    }

    static readonly Lazy<MetadataReference[]> Host = new(() =>
    {
        var framework = ScriptCompiler.Framework.Value ?? throw new InvalidOperationException(
            "找不到 .NET 10 引用程序集，请安装 .NET 10 SDK 后重新打开项目。");
        var references = new List<MetadataReference>(framework);
        foreach (var name in new[] { "Maxy.Editor", "Maxy.Runtime", "Maxy.Core", "Maxy.Graphics.Vulkan",
                     "Avalonia", "Avalonia.Base", "Avalonia.Controls", "Avalonia.Markup", "Avalonia.Markup.Xaml" })
        {
            // Host assemblies stay alive for the process. This works for the single-file
            // distribution too, where there may be no adjacent Avalonia DLLs.
            var assembly = AssemblyLoadContext.Default.LoadFromAssemblyName(new AssemblyName(name));
            references.Add(GameMetadata(AppContext.BaseDirectory, assembly).GetReference());
        }
        return references.ToArray();
    });

    static IEnumerable<string> Sources(DirectoryInfo dir, CancellationToken token)
    {
        foreach (var item in dir.EnumerateFileSystemInfos())
        {
            token.ThrowIfCancellationRequested();
            if (item.Name.StartsWith('.') || item.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
            if (item is DirectoryInfo sub)
            {
                if (sub.Name.Equals("obj", StringComparison.OrdinalIgnoreCase) ||
                    sub.Name.Equals("bin", StringComparison.OrdinalIgnoreCase) ||
                    sub.Name.Equals("SDK", StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var file in Sources(sub, token)) yield return file;
            }
            else if (item.Extension.Equals(".cs", StringComparison.OrdinalIgnoreCase)) yield return item.FullName;
        }
    }

    // Use the actual loaded image, even during a staged install or a failed game script reload.
    static unsafe AssemblyMetadata GameMetadata(string root, Assembly game)
    {
        if (game.TryGetRawMetadata(out byte* blob, out int length))
            return AssemblyMetadata.Create(ModuleMetadata.CreateFromMetadata((IntPtr)blob, length));

        var path = string.IsNullOrEmpty(game.Location) ? Path.Combine(root, "Bin", game.GetName().Name + ".dll") : game.Location;
        var metadata = AssemblyMetadata.CreateFromImage(File.ReadAllBytes(path));
        if (metadata.GetModules()[0].GetModuleVersionId() == game.ManifestModule.ModuleVersionId) return metadata;
        metadata.Dispose();
        throw new InvalidOperationException("游戏模块已更改，请先更新游戏脚本再加载扩展。");
    }

    public static Task<ExtensionCompiler> LoadAsync(string root, Assembly game, CancellationToken token) =>
        Task.Run(() =>
        {
            try { return Compile(root, game, token); }
            finally { GC.KeepAlive(game); } // Keep borrowed metadata valid until Roslyn is finished.
        }, token);

    static ExtensionCompiler Compile(string root, Assembly game, CancellationToken token)
    {
        var directory = new DirectoryInfo(Path.Combine(root, "Editor"));
        if (!directory.Exists) return new();
        var files = Sources(directory, token).Order(StringComparer.Ordinal).ToArray();
        if (files.Length == 0) return new();
        var parse = ScriptCompiler.Parse.WithPreprocessorSymbols(ScriptCompiler.Parse.PreprocessorSymbolNames.Append("MAXY_EDITOR"));
        var trees = new List<SyntaxTree> { CSharpSyntaxTree.ParseText(ScriptCompiler.Usings, parse, encoding: Encoding.UTF8) };
        foreach (var file in files)
        {
            token.ThrowIfCancellationRequested();
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            trees.Add(CSharpSyntaxTree.ParseText(SourceText.From(stream, Encoding.UTF8), parse, file, token));
        }

        using var metadata = GameMetadata(root, game);
        var compilation = CSharpCompilation.Create("Maxy.Project.Editor", trees, Host.Value.Append(metadata.GetReference()),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, deterministic: true,
                optimizationLevel: OptimizationLevel.Release, nullableContextOptions: NullableContextOptions.Enable));
        using var dll = new MemoryStream();
        var result = compilation.Emit(dll, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.Embedded),
            cancellationToken: token);
        var issues = result.Diagnostics.Where(d => !d.IsSuppressed && d.Severity is DiagnosticSeverity.Error or DiagnosticSeverity.Warning)
            .Select(d =>
            {
                var span = d.Location.GetLineSpan();
                var line = span.StartLinePosition;
                string? path = d.Location.SourceTree?.FilePath;
                return new ScriptIssue(d.Severity == DiagnosticSeverity.Error, $"扩展  {d.Id}  {d.GetMessage()}", d.ToString(),
                    path, span.IsValid ? line.Line + 1 : 0, span.IsValid ? line.Character + 1 : 0);
            }).ToArray();
        if (!result.Success) throw new ExtensionCompileException(issues);
        token.ThrowIfCancellationRequested();
        var extension = new ExtensionCompiler { context = new ExtensionContext(game), Issues = issues };
        try
        {
            dll.Position = 0;
            extension.Assembly = extension.context.LoadFromStream(dll);
            token.ThrowIfCancellationRequested();
            return extension;
        }
        catch { extension.Dispose(); throw; }
    }
}
