using System.Text.Json;
using System.Text.Json.Nodes;
using Goatload.Core.Commands;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Goatload.Cli;

/// <summary>
/// goatload mcp: an MCP server on stdin/stdout whose tools are the catalog's. Private commands and arguments are left
/// out, and no request carries the command line's unlock token, so private downloads don't exist here.
/// </summary>
internal static class Mcp
{
    private const string Instructions =
        "Goatload is a download manager for Windows that runs in the tray. Downloads have numbers (id) from list_downloads; " +
        "most tools take one. Sizes are in bytes, speeds in bytes per second. Torrents wait for their files to be picked: " +
        "add_torrent, then list_torrent_files, then start_torrent. To download the files a web page links to: list_page_files, " +
        "show the person what's there, then grab_page_files with the same filters or the file numbers they want. Folders are full Windows paths.";

    public static IReadOnlyList<CommandDef> Commands { get; } = [.. Catalog.All.Where(c => c.ForMcp)];

    public static IList<Tool> Tools() => [.. Commands.Select(ToTool)];

    public static Tool ToTool(CommandDef c) => new()
    {
        Name = c.Tool,
        Title = c.Name,
        Description = c.Summary,
        InputSchema = JsonSerializer.SerializeToElement(Schema(c)),
        Annotations = new ToolAnnotations
        {
            ReadOnlyHint = c.ReadOnly,
            DestructiveHint = c.Destructive,
            OpenWorldHint = c.Name is "add" or "video add" or "video qualities" or "torrent add" or "grab" or "grab list",
        },
    };

    private static JsonObject Schema(CommandDef c)
    {
        var props = new JsonObject();
        foreach (var a in c.McpArgs)
        {
            var p = new JsonObject
            {
                ["type"] = a.Type switch
                {
                    ArgType.Int => "integer",
                    ArgType.Number => "number",
                    ArgType.Bool => "boolean",
                    ArgType.List or ArgType.IntList => "array",
                    _ => "string",
                },
                ["description"] = a.Help,
            };
            if (a.Type == ArgType.List) p["items"] = new JsonObject { ["type"] = "string" };
            if (a.Type == ArgType.IntList) p["items"] = new JsonObject { ["type"] = "integer" };
            if (a.Choices != null) p["enum"] = new JsonArray([.. a.Choices.Select(x => (JsonNode)x)]);
            props[a.Name] = p;
        }
        return new JsonObject
        {
            ["type"] = "object",
            ["properties"] = props,
            ["required"] = new JsonArray([.. c.McpArgs.Where(a => a.Required).Select(a => (JsonNode)a.Name)]),
            ["additionalProperties"] = false,
        };
    }

    public static async Task<int> RunAsync()
    {
        var options = new McpServerOptions
        {
            ServerInfo = new Implementation { Name = "goatload", Version = typeof(Catalog).Assembly.GetName().Version?.ToString(3) ?? "1.0.0" },
            ServerInstructions = Instructions,
            Capabilities = new ServerCapabilities { Tools = new ToolsCapability() },
            Handlers = new McpServerHandlers
            {
                ListToolsHandler = (_, _) => ValueTask.FromResult(new ListToolsResult { Tools = Tools() }),
                CallToolHandler = async (ctx, _) => await CallAsync(ctx.Params!.Name, ctx.Params.Arguments),
            },
        };
        await using var server = McpServer.Create(new StdioServerTransport("goatload"), options);
        await server.RunAsync();
        return 0;
    }

    public static async Task<CallToolResult> CallAsync(string tool, IDictionary<string, JsonElement>? arguments)
    {
        var c = Commands.FirstOrDefault(x => x.Tool == tool);
        if (c == null) return Text($"Goatload has no tool {tool}.", error: true);
        var args = new JsonObject();
        foreach (var (k, v) in arguments ?? new Dictionary<string, JsonElement>())
        {
            // A private argument is as unknown here as a made-up one.
            if (c.Args.FirstOrDefault(a => a.Name == k) is { PrivateOnly: true }) return Text($"{c.Tool} has no argument {k}.", error: true);
            args[k] = JsonNode.Parse(v.GetRawText());
        }
        // Never a token: the command line's unlock is not this server's.
        var msg = new JsonObject { ["type"] = "cmd", ["name"] = c.Name, ["args"] = args, ["surface"] = "mcp" };
        var reply = await AppLink.SendAsync(msg, TimeSpan.FromMinutes(2));
        if (reply == null) return Text("Goatload isn't running and couldn't be started.", error: true);
        if (reply["ok"]?.GetValue<bool>() != true) return Text(reply["error"]?.GetValue<string>() ?? "Goatload couldn't do that.", error: true);
        return Text(reply["result"]?.ToJsonString(Render.Indented) ?? "null", error: false);
    }

    private static CallToolResult Text(string text, bool error) => new() { Content = [new TextContentBlock { Text = text }], IsError = error };
}
