using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Maxy.Generators;

/// <summary>Fixed-width, deterministic replication codecs. No assembly scans or dynamic calls.</summary>
[Generator(LanguageNames.CSharp)]
public sealed class ReplicationGenerator : IIncrementalGenerator
{
    private const string Replicated = "Maxy.Networking.ReplicatedAttribute";
    private const string ServerRpc = "Maxy.Networking.ServerRpcAttribute";
    private const string ObserversRpc = "Maxy.Networking.ObserversRpcAttribute";
    private const string TargetRpc = "Maxy.Networking.TargetRpcAttribute";
    private const string Reader = "global::LiteNetLib.Utils.NetDataReader";
    private const string Writer = "global::LiteNetLib.Utils.NetDataWriter";
    private static readonly DiagnosticDescriptor InvalidType = Error("MAXY101", "{0} 必须是非泛型、顶层的 public partial class，且继承 Maxy.Component");
    private static readonly DiagnosticDescriptor InvalidField = Error("MAXY102", "同步成员 {0} 须是可读写的实例字段或属性，类型须为定长数值、bool、Guid、Vector2/3/4 或 Quaternion");
    private static readonly DiagnosticDescriptor InvalidRpc = Error("MAXY103", "RPC {0} 须是非泛型、非异步的 void 实例方法，仅接受定长值参数，显式编号须大于零");
    private static readonly DiagnosticDescriptor DuplicateRpc = Error("MAXY104", "RPC {0} 的编号或方法名重复");
    private static readonly DiagnosticDescriptor ReservedMember = Error("MAXY105", "成员 {0} 与自动生成的联机接口重名");

    private static DiagnosticDescriptor Error(string id, string text) =>
        new(id, "无效的网络复制声明", text, "Maxy.Networking", DiagnosticSeverity.Error, true);

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var classes = context.SyntaxProvider.CreateSyntaxProvider(
            static (node, _) => node is TypeDeclarationSyntax type && type.Members.Any(m => m.AttributeLists.Count != 0),
            static (ctx, token) => FindType(ctx, token)).Where(static type => type != null);
        context.RegisterSourceOutput(classes, static (ctx, type) => Generate(ctx, type!));
    }

    // Emit once per type even when several partial declarations carry attributes.
    private static INamedTypeSymbol? FindType(GeneratorSyntaxContext context, CancellationToken token)
    {
        var declaration = (TypeDeclarationSyntax)context.Node;
        if (context.SemanticModel.GetDeclaredSymbol(declaration, token) is not INamedTypeSymbol type) return null;
        foreach (var member in type.GetMembers())
        foreach (var a in member.GetAttributes())
            if (a.AttributeClass?.ToDisplayString() is Replicated or ServerRpc or ObserversRpc or TargetRpc &&
                a.ApplicationSyntaxReference is { } reference)
                return declaration.SyntaxTree == reference.SyntaxTree && declaration.Span.Contains(reference.Span) &&
                    reference.GetSyntax(token).FirstAncestorOrSelf<TypeDeclarationSyntax>()?.Span == declaration.Span ? type : null;
        return null;
    }

    private sealed record Wire(string Name, string Getter, int Bytes, int Lanes = 1)
    {
        public string Read()
        {
            string scalar = $"reader.Get{Getter}()";
            return Lanes == 1 ? scalar : $"new {Name}({string.Join(", ", Enumerable.Repeat(scalar, Lanes))})";
        }

        public IEnumerable<string> Parts(string value) =>
            Lanes == 1 ? [value] : "XYZW".Take(Lanes).Select(c => $"{value}.{c}");

        public string? Invalid(string local) => Name switch
        {
            "bool" => $"{local} > 1",
            "double" => $"!double.IsFinite({local})",
            _ when Getter == "Float" => string.Join(" || ", Parts(local).Select(p => $"!float.IsFinite({p})")),
            _ => null
        };

        public string Convert(string local) => Name == "bool" ? $"{local} != 0" : local;
    }

    private static Wire? Describe(ITypeSymbol type)
    {
        var name = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        return name switch
        {
            "bool" or "byte" => new(name, "Byte", 1),
            "sbyte" => new(name, "SByte", 1),
            "short" => new(name, "Short", 2),
            "ushort" => new(name, "UShort", 2),
            "int" => new(name, "Int", 4),
            "uint" => new(name, "UInt", 4),
            "long" => new(name, "Long", 8),
            "ulong" => new(name, "ULong", 8),
            "float" => new(name, "Float", 4),
            "double" => new(name, "Double", 8),
            "global::System.Guid" => new(name, "Guid", 16),
            "global::System.Numerics.Vector2" => new(name, "Float", 8, 2),
            "global::System.Numerics.Vector3" => new(name, "Float", 12, 3),
            "global::System.Numerics.Vector4" or "global::System.Numerics.Quaternion" => new(name, "Float", 16, 4),
            _ => null
        };
    }

    private sealed record Field(string Name, Wire Value, bool Owner);
    private sealed record Action(ushort Id, string Name, Wire[] Args, string Route, bool ExcludeOwner);

    private static void Generate(SourceProductionContext ctx, INamedTypeSymbol type)
    {
        bool invalid = false;
        void Report(DiagnosticDescriptor diagnostic, ISymbol member)
        {
            ctx.ReportDiagnostic(Diagnostic.Create(diagnostic, member.Locations.FirstOrDefault(), member.Name));
            invalid = true;
        }
        var parent = type.BaseType;
        while (parent != null && parent.ToDisplayString() != "Maxy.Component") parent = parent.BaseType;
        if (parent == null || type.IsGenericType || type.IsRecord || type.ContainingType != null ||
            type.DeclaredAccessibility != Accessibility.Public ||
            type.DeclaringSyntaxReferences.Any(d => d.GetSyntax(ctx.CancellationToken) is not ClassDeclarationSyntax c ||
                !c.Modifiers.Any(SyntaxKind.PartialKeyword)))
        {
            Report(InvalidType, type);
            return;
        }
        List<Field> fields = [];
        List<Action> actions = [];
        HashSet<string> reserved = ["WriteSnapshot","TryReadSnapshot","TryInvokeServerRpc","TryInvokeClientRpc","NetworkSchema","SchemaId"];
        foreach (var member in type.GetMembers().OrderBy(m => m.Name, StringComparer.Ordinal))
        foreach (var attr in member.GetAttributes())
        {
            switch (attr.AttributeClass?.ToDisplayString())
            {
                case Replicated:
                    var wire = member switch
                    {
                        IFieldSymbol { IsReadOnly: false, IsConst: false, IsImplicitlyDeclared: false } f => Describe(f.Type),
                        IPropertySymbol { IsIndexer: false, GetMethod: not null, SetMethod.IsInitOnly: false,
                            ExplicitInterfaceImplementations.IsEmpty: true } p => Describe(p.Type),
                        _ => null
                    };
                    if (member.IsStatic || wire == null) Report(InvalidField, member);
                    else fields.Add(new(member.Name, wire,
                        attr.NamedArguments.Any(a => a.Key == "OwnerOnly" && a.Value.Value is true)));
                    break;
                case ServerRpc:
                case ObserversRpc:
                case TargetRpc:
                    var id = attr.ConstructorArguments is [{ Value: ushort number }] ? number : (ushort)0;
                    if (member is not IMethodSymbol { IsStatic: false, IsAsync: false, ReturnsVoid: true,
                            IsGenericMethod: false, MethodKind: MethodKind.Ordinary } method ||
                        (attr.ConstructorArguments.Length != 0 && id == 0) ||
                        method.Parameters.Any(p => p.RefKind != RefKind.None || Describe(p.Type) == null))
                        Report(InvalidRpc, member);
                    else if (actions.Any(r => (id != 0 && r.Id == id) || r.Name == member.Name)) Report(DuplicateRpc, member);
                    else
                    {
                        actions.Add(new(id, method.Name, method.Parameters.Select(p => Describe(p.Type)!).ToArray(),
                            attr.AttributeClass!.ToDisplayString(),
                            attr.NamedArguments.Any(a => a.Key == "ExcludeOwner" && a.Value.Value is true)));
                        reserved.Add($"Send{method.Name}Rpc");
                        reserved.Add($"Write{method.Name}Rpc");
                    }
                    break;
            }
        }
        foreach (var member in type.GetMembers())
            if (reserved.Contains(member.Name)) Report(ReservedMember, member);
        if (invalid) return;

        // Members were sorted ordinally. Auto IDs skip every explicitly reserved number.
        var taken = new HashSet<ushort>(actions.Select(a => a.Id));
        ushort next = 1;
        for (int i = 0; i < actions.Count; i++)
        {
            if (actions[i].Id != 0) continue;
            while (next != 0 && taken.Contains(next)) next++;
            if (next == 0) { Report(InvalidRpc, type); return; }
            actions[i] = actions[i] with { Id = next++ };
        }
        var ns = type.ContainingNamespace;
        var code = new StringBuilder("// <auto-generated/>\n#nullable enable\n");
        if (!ns.IsGlobalNamespace) code.AppendLine($"namespace {ns.ToDisplayString()};");
        code.AppendLine($"public partial class @{type.Name} : global::Maxy.Networking.IReplicatedComponent")
            .AppendLine("{")
            .AppendLine($"    public const ulong NetworkSchema = {Schema(type, fields, actions)}UL;")
            .AppendLine("    public static ulong SchemaId => NetworkSchema;");
        EmitSnapshots(code, fields);
        EmitActions(code, actions, type.Name);
        code.AppendLine("}");
        ctx.AddSource($"{type.ToDisplayString()}.Replication.g.cs", code.ToString());
    }

    // Stable protocol layout fingerprint, not an authentication mechanism.
    private static ulong Schema(INamedTypeSymbol type, List<Field> fields, List<Action> actions)
    {
        var shape = new StringBuilder("Maxy/1|").Append(type.ToDisplayString());
        foreach (var f in fields) shape.Append($"|F:{f.Name}:{f.Value.Name}:{f.Owner}");
        foreach (var r in actions) shape.Append($"|R:{r.Route}:{r.ExcludeOwner}:{r.Id}:{r.Name}:{string.Join(",",r.Args.Select(a => a.Name))}");
        ulong result = 14695981039346656037UL;
        foreach (char c in shape.ToString()) result = unchecked((result ^ c) * 1099511628211UL);
        return result;
    }


    private static void EmitSnapshots(StringBuilder code, List<Field> fields)
    {
        code.AppendLine($"    public void WriteSnapshot({Writer} writer, bool isOwner)").AppendLine("    {");
        for (int i = 0; i < fields.Count; i++)
        {
            var f = fields[i];
            if (f.Owner) code.AppendLine("        if (isOwner)");
            code.AppendLine("        {").AppendLine($"            var item = this.@{f.Name};");
            foreach (var part in f.Value.Parts("item")) code.AppendLine($"            writer.Put({part});");
            code.AppendLine("        }");
        }
        int normalSize = fields.Where(f => !f.Owner).Sum(f => f.Value.Bytes);
        int ownerSize = fields.Sum(f => f.Value.Bytes);
        code.AppendLine("    }").AppendLine($"    public bool TryReadSnapshot({Reader} reader, bool isOwner)")
            .AppendLine("    {").AppendLine($"        if (reader.AvailableBytes < (isOwner ? {ownerSize} : {normalSize})) return false;");
        if (fields.Any(f => f.Value.Invalid("x") != null)) code.AppendLine("        int start = reader.Position;");
        for (int i = 0; i < fields.Count; i++)
        {
            var f = fields[i];
            var read = f.Value.Read();
            if (f.Owner) read = $"isOwner ? {read} : default";
            code.AppendLine($"        var v{i} = {read};");
            if (f.Value.Invalid($"v{i}") is { } invalid)
                code.AppendLine($"        if ({invalid}) {{ reader.SetPosition(start); return false; }}");
        }
        // Commit only after all fields have decoded successfully. Reset private fields on ownership loss.
        for (int i = 0; i < fields.Count; i++)
            code.AppendLine($"        this.@{fields[i].Name} = {fields[i].Value.Convert($"v{i}")};");
        code.AppendLine("        return true;").AppendLine("    }");
    }

    private static void EmitActions(StringBuilder code, List<Action> actions, string typeName)
    {
        foreach (var a in actions)
        {
            code.Append($"    public static void Write{a.Name}Rpc({Writer} writer");
            for (int i = 0; i < a.Args.Length; i++) code.Append($", {a.Args[i].Name} arg{i}");
            code.AppendLine(")").AppendLine("    {").AppendLine($"        writer.Put((ushort){a.Id});");
            for (int i = 0; i < a.Args.Length; i++)
            foreach (string part in a.Args[i].Parts($"arg{i}")) code.AppendLine($"        writer.Put({part});");
            code.AppendLine("    }");
        }
        foreach (var a in actions)
        {
            var result = a.Route == ServerRpc ? "bool" : "int";
            var host = a.Route == ServerRpc ? "GameClient client" : "GameServer server";
            code.Append($"    public {result} Send{a.Name}Rpc(global::Maxy.Networking.{host}");
            if (a.Route == TargetRpc) code.Append(", global::System.Guid target");
            for (int i = 0; i < a.Args.Length; i++) code.Append($", {a.Args[i].Name} arg{i}");
            code.AppendLine(")");
            string encode = $"Write{a.Name}Rpc";
            if (a.Args.Length > 0)
                encode = $"writer => {encode}(writer, {string.Join(", ", a.Args.Select((_,i) => $"arg{i}"))})";
            if (a.Route == ServerRpc)
            {
                code.AppendLine($"        => this.IsAttached && global::System.Object.ReferenceEquals(client.Objects.Find<@{typeName}>(this.Entity.Id), this)")
                    .AppendLine($"            && client.SendRpc(this.Entity.Id, {encode});");
            }
            else
            {
                string target = a.Route == TargetRpc ? "target" : "null";
                string exclude = a.ExcludeOwner ? "true" : "false";
                code.AppendLine($"        => server.SendClientRpc(this, {target}, {exclude}, {encode});");
            }
        }
        code.AppendLine($"    public bool TryInvokeServerRpc({Reader} reader, bool isOwner)");
        EmitDispatch(code, actions.Where(a => a.Route == ServerRpc).ToArray(), true);
        code.AppendLine($"    public bool TryInvokeClientRpc({Reader} reader)");
        EmitDispatch(code, actions.Where(a => a.Route != ServerRpc).ToArray(), false);
    }

    private static void EmitDispatch(StringBuilder code, Action[] actions, bool server)
    {
        if (actions.Length == 0)
        {
            code.AppendLine("        => false;");
            return;
        }
        code.AppendLine("    {").AppendLine(server ? "        if (!isOwner || reader.AvailableBytes < 2) return false;"
            : "        if (reader.AvailableBytes < 2) return false;")
            .AppendLine("        int start = reader.Position;")
            .AppendLine("        switch (reader.GetUShort())").AppendLine("        {");
        foreach (var a in actions)
        {
            code.AppendLine($"            case {a.Id} when reader.AvailableBytes == {a.Args.Sum(p => p.Bytes)}:")
                .AppendLine("            {");
            for (int i = 0; i < a.Args.Length; i++)
            {
                code.AppendLine($"                var v{i} = {a.Args[i].Read()};");
                if (a.Args[i].Invalid($"v{i}") is { } invalid)
                    code.AppendLine($"                if ({invalid}) break;");
            }
            code.AppendLine($"                this.@{a.Name}({string.Join(", ", a.Args.Select((arg,i) => arg.Convert($"v{i}")))});")
                .AppendLine("                return true;").AppendLine("            }");
        }
        code.AppendLine("        }").AppendLine("        reader.SetPosition(start);")
            .AppendLine("        return false;").AppendLine("    }");
    }
}
