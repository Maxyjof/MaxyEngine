using System.Collections.Immutable;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Maxy.Generators;

/// <summary>Generate typed factories and assignments so that the native host needs no assembly scan.</summary>
[Generator(LanguageNames.CSharp)]
public sealed class BehaviourGenerator : IIncrementalGenerator
{
    // Equatable output keeps edits to Update bodies from invalidating the aggregate registry.
    private sealed record Entry(string Type, string? ScriptKey, string Code);
    private static readonly DiagnosticDescriptor Duplicate = new("MAXY001", "重复组件名称",
        "组件 {0} 与 {1} 使用相同场景名称，请重命名其中一个组件", "Maxy", DiagnosticSeverity.Error, true);

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var entries = context.SyntaxProvider.CreateSyntaxProvider(
            static (node, _) => node is ClassDeclarationSyntax { BaseList: not null },
            static (syntax, token) => Describe(syntax, token)).Where(static e => e != null);
        context.RegisterSourceOutput(entries.Collect(), static (output, items) => Emit(output, items));
    }

    private static Entry? Describe(GeneratorSyntaxContext syntax, CancellationToken token)
    {
        var declaration = (ClassDeclarationSyntax)syntax.Node;
        if (syntax.SemanticModel.GetDeclaredSymbol(declaration, token) is not INamedTypeSymbol type ||
            type.IsAbstract || type.IsGenericType || type.DeclaredAccessibility != Accessibility.Public) return null;
        var name = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        if (type.ContainingType == null && declaration.Modifiers.Any(SyntaxKind.PartialKeyword) &&
            type.AllInterfaces.Any(i => i.ToDisplayString() == "Maxy.Runtime.IGameModule") &&
            !type.AllInterfaces.Any(i => i.ToDisplayString() == "Maxy.Runtime.IBehaviourProvider"))
        {
            var ns = type.ContainingNamespace.IsGlobalNamespace ? "" : $"namespace {type.ContainingNamespace.ToDisplayString()};\n";
            return new(name, null, $"{ns}public partial class @{type.Name} : global::Maxy.Runtime.IBehaviourProvider");
        }

        for (var outer = type.ContainingType; outer != null; outer = outer.ContainingType)
            if (outer.IsGenericType || outer.DeclaredAccessibility != Accessibility.Public) return null;
        if (!Bases(type.BaseType).Any(b => b.ToDisplayString() == "Maxy.Runtime.Behaviour") ||
            !type.InstanceConstructors.Any(c => c.Parameters.IsEmpty && c.DeclaredAccessibility == Accessibility.Public))
            return null;

        var fields = new StringBuilder();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var owner in Bases(type))
        foreach (var p in owner.GetMembers().OfType<IPropertySymbol>())
        {
            if (p.IsStatic || p.IsIndexer || p.Type.SpecialType != SpecialType.System_Single ||
                p.GetMethod?.DeclaredAccessibility != Accessibility.Public ||
                p.SetMethod?.DeclaredAccessibility != Accessibility.Public || p.SetMethod.IsInitOnly ||
                !seen.Add(p.Name)) continue;
            var (title, unit) = Label(p);
            var declaring = owner.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            fields.AppendLine(",").Append($"            new global::Maxy.Runtime.BehaviourField<{name}>(")
                .Append($"{Quote(p.Name)}, {title}, {unit}, (({declaring})prototype).@{p.Name}, ")
                .Append($"static (c, v) => (({declaring})c).@{p.Name} = v)");
        }
        var code = new StringBuilder().AppendLine("    {");
        // Read actual defaults once, including property initializers and constructor assignments.
        if (fields.Length != 0) code.AppendLine($"        var prototype = new {name}();");
        code.Append($"        registry.Add({Quote(type.Name)}, {Label(type).Title}, static () => new {name}()")
            .Append(fields).AppendLine(");");
        var icon = Bases(type).SelectMany(t => t.GetAttributes()).FirstOrDefault(a =>
            a.AttributeClass?.ToDisplayString() == "Maxy.Runtime.EditorIconAttribute");
        if (icon?.ConstructorArguments is [{ Value: string key }, var path])
            code.AppendLine($"        registry.SetIcon({Quote(type.Name)}, {Quote(key)}, {Quote(path.Value as string ?? "")});");
        code.AppendLine("    }");
        return new(name, type.Name, code.ToString());
    }

    private static IEnumerable<INamedTypeSymbol> Bases(INamedTypeSymbol? type)
    {
        for (; type != null; type = type.BaseType) yield return type;
    }

    private static string Quote(string value) => SymbolDisplay.FormatLiteral(value, true);

    private static (string Title, string Unit) Label(ISymbol symbol)
    {
        for (ISymbol? current = symbol; current != null; current = current switch
        {
            IPropertySymbol p => p.OverriddenProperty,
            INamedTypeSymbol t => t.BaseType,
            _ => null
        })
        {
            var label = current.GetAttributes().FirstOrDefault(a =>
                a.AttributeClass?.ToDisplayString() == "Maxy.Runtime.InspectorLabelAttribute");
            if (label?.ConstructorArguments is [{ Value: string title }, var unit])
                return (Quote(title), Quote(unit.Value as string ?? ""));
        }
        return (Quote(symbol.Name), Quote(""));
    }

    private static void Emit(SourceProductionContext output, ImmutableArray<Entry?> items)
    {
        var all = items.OfType<Entry>().DistinctBy(e => e.Type).OrderBy(e => e.Type, StringComparer.Ordinal).ToArray();
        var scripts = new Dictionary<string, Entry>(StringComparer.Ordinal);
        foreach (var entry in all)
            if (entry.ScriptKey is string key && !scripts.TryAdd(key, entry))
                output.ReportDiagnostic(Diagnostic.Create(Duplicate, Location.None, scripts[key].Type, entry.Type));

        int index = 0;
        foreach (var module in all.Where(e => e.ScriptKey == null))
        {
            var source = new StringBuilder("// <auto-generated/>\n").AppendLine(module.Code).AppendLine("{")
                .AppendLine("    void global::Maxy.Runtime.IBehaviourProvider.Register(global::Maxy.Runtime.BehaviourRegistry registry)")
                .AppendLine("    {");
            foreach (var script in scripts.Values) source.Append(script.Code);
            source.AppendLine("    }").AppendLine("}");
            output.AddSource($"MaxyRegistry{index++}.g.cs", source.ToString());
        }
    }
}
