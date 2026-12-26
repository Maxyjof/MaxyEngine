using System.Text;
using System.Text.RegularExpressions;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;

namespace Maxy.Mcp;

// Only read <explicit root>/<name>/SKILL.md. Never load scripts or follow folder links.
internal sealed class LocalPrompts(string? root)
{
    sealed record Skill(string Name, string Description, string Body);

    static Skill? Read(string folder)
    {
        const int limit = 64 * 1024;
        var name = Path.GetFileName(folder);
        if (!Regex.IsMatch(name, @"\A[A-Za-z0-9_-]{1,64}\z")) return null;
        var file = new FileInfo(Path.Combine(folder, "SKILL.md"));
        if (File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint) || !file.Exists ||
            file.Attributes.HasFlag(FileAttributes.ReparsePoint) || file.Length > limit) return null;
        using var stream = file.OpenRead();
        if (stream.Length > limit) return null;
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        var text = new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF').ReplaceLineEndings("\n");
        var description = name;
        if (text.StartsWith("---\n", StringComparison.Ordinal) && text.IndexOf("\n---\n", 4, StringComparison.Ordinal) is >= 0 and var end)
        {
            foreach (var line in text[4..end].Split('\n'))
                if (line.StartsWith("description:", StringComparison.OrdinalIgnoreCase))
                    description = line["description:".Length..].Trim().Trim('"');
            text = text[(end + 5)..];
        }
        return string.IsNullOrWhiteSpace(text) ? null : new(name, description, text);
    }

    IEnumerable<Skill> Scan()
    {
        if (root == null || !Directory.Exists(root)) yield break;
        foreach (var folder in Directory.EnumerateDirectories(root).Order(StringComparer.Ordinal))
        {
            Skill? skill;
            try { skill = Read(folder); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DecoderFallbackException) { continue; }
            if (skill != null) yield return skill;
        }
    }

    public List<Prompt> List() => Scan().Select(s => new Prompt
    {
        Name = s.Name,
        Description = s.Description,
        Arguments = s.Body.Contains("{{input}}", StringComparison.Ordinal)
            ? [new PromptArgument { Name = "input", Description = "Text substituted for {{input}}.", Required = true }] : []
    }).ToList();

    public GetPromptResult Get(GetPromptRequestParams request)
    {
        var prompt = Scan().FirstOrDefault(s => s.Name == request.Name)
            ?? throw new McpProtocolException("Unknown skill", McpErrorCode.InvalidParams);
        var body = prompt.Body;
        if (body.Contains("{{input}}", StringComparison.Ordinal))
        {
            if (request.Arguments == null || !request.Arguments.TryGetValue("input", out var input) || input.ValueKind != System.Text.Json.JsonValueKind.String)
                throw new McpProtocolException("Missing skill input", McpErrorCode.InvalidParams);
            body = body.Replace("{{input}}", input.GetString(), StringComparison.Ordinal);
        }
        return new GetPromptResult
        {
            Description = prompt.Description,
            Messages = [new PromptMessage { Role = Role.User, Content = new TextContentBlock { Text = body } }]
        };
    }
}
