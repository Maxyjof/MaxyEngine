using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Maxy.Mcp;

int? pid = null;
string? skills = null;
bool readOnly = false;
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--pid" when i + 1 < args.Length && int.TryParse(args[i + 1], out var value) && value > 0:
            pid = value;
            i++;
            break;
        case "--skills" when i + 1 < args.Length && Directory.Exists(args[i + 1]):
            skills = Path.GetFullPath(args[++i]);
            break;
        case "--read-only": readOnly = true; break;
        default:
            Console.Error.WriteLine("Maxy.Mcp [--pid <Studio PID>] [--skills <existing directory>] [--read-only]");
            return args[i] is "--help" or "-h" ? 0 : 2;
    }
}

var tools = new EditorTools(pid, readOnly);
var prompts = new LocalPrompts(skills);
var options = new McpServerOptions
{
    ServerInfo = new Implementation { Name = "Maxy Studio", Version = "0.3.7" },
    ServerInstructions = "Inspect maxy_status and maxy_tree before editing. Prefer object GUIDs. Changes are in memory until maxy_save. Play mode changes are temporary.",
    Handlers = new McpServerHandlers
    {
        ListToolsHandler = (_, _) => ValueTask.FromResult(new ListToolsResult { Tools = tools.List() }),
        CallToolHandler = (req, token) => tools.CallAsync(req.Params!, token),
        ListPromptsHandler = (_, _) => ValueTask.FromResult(new ListPromptsResult { Prompts = prompts.List() }),
        GetPromptHandler = (req, _) => ValueTask.FromResult(prompts.Get(req.Params!))
    }
};
await using var server = McpServer.Create(new StdioServerTransport(options), options);
await server.RunAsync();
return 0;
