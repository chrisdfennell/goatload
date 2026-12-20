using System.Diagnostics;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Goatload.Cli;
using Goatload.Core;
using Goatload.Core.Commands;
using Goatload.Core.Ipc;

namespace Goatload.Integration.Tests;

/// <summary>The built goatload.exe and Goatload.exe, run as a separate instance with its own data folder.</summary>
public sealed class Instance : IAsyncDisposable
{
    private static readonly string Repo = FindRepo();
    private static readonly string Config = AppContext.BaseDirectory.Contains(@"\Release\", StringComparison.OrdinalIgnoreCase) ? "Release" : "Debug";
    public static readonly string CliExe = Path.Combine(Repo, "src", "Goatload.Cli", "bin", Config, "net10.0-windows", "goatload.exe");
    public static readonly string AppExe = Path.Combine(Repo, "src", "Goatload.App", "bin", Config, "net10.0-windows", "Goatload.exe");

    public string Data { get; } = Directory.CreateTempSubdirectory("goatload-cli-").FullName;
    public string Downloads => Path.Combine(Data, "dl");
    public string Pipe => "Goatload-" + WindowsIdentity.GetCurrent().User!.Value + AppPaths.SuffixFor(Data);

    public Instance()
    {
        // No first-run setup window, downloads into the temp folder.
        File.WriteAllText(Path.Combine(Data, "settings.json"),
            JsonSerializer.Serialize(new { FirstRunDone = true, DownloadRoot = Downloads }));
    }

    private static string FindRepo()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "Goatload.slnx"))) return d.FullName;
        throw new InvalidOperationException("repo root not found");
    }

    public ProcessStartInfo Start(params string[] args)
    {
        var psi = new ProcessStartInfo(CliExe)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment[AppPaths.DataVariable] = Data;
        psi.Environment["GOATLOAD_APP"] = AppExe;
        return psi;
    }

    public async Task<(int Code, string Out, string Err)> RunAsync(params string[] args)
    {
        using var p = Process.Start(Start(args))!;
        p.StandardInput.Close();
        var (o, e) = (p.StandardOutput.ReadToEndAsync(), p.StandardError.ReadToEndAsync());
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await p.WaitForExitAsync(cts.Token);
        return (p.ExitCode, await o, await e);
    }

    public async Task<JsonNode> JsonAsync(params string[] args)
    {
        var (code, o, e) = await RunAsync([.. args, "--json"]);
        Assert.True(code == 0, $"goatload {string.Join(' ', args)} -> {code}: {e}");
        return JsonNode.Parse(o)!;
    }

    /// <summary>Straight onto the pipe, as the command line does after its PIN prompt (which needs a real terminal).</summary>
    public async Task<JsonNode> PipeAsync(JsonObject msg)
    {
        msg["type"] = "cmd";
        var reply = await PipeClient.SendAsync(Pipe, JsonSerializer.SerializeToUtf8Bytes(msg), TimeSpan.FromSeconds(2), TimeSpan.FromMinutes(1));
        return JsonNode.Parse(reply ?? throw new InvalidOperationException("no answer"))!;
    }

    public async ValueTask DisposeAsync()
    {
        if (await PipeClient.SendAsync(Pipe, """{"type":"quit"}"""u8.ToArray(), TimeSpan.FromSeconds(1)) != null)
        {
            var clock = Stopwatch.StartNew();
            while (clock.Elapsed < TimeSpan.FromSeconds(30) && await PipeClient.SendAsync(Pipe, """{"type":"hello"}"""u8.ToArray(), TimeSpan.FromMilliseconds(300)) != null)
                await Task.Delay(300);
            await Task.Delay(1000); // aria2 and the database close after the pipe
        }
        try { Directory.Delete(Data, true); } catch { }
    }
}

/// <summary>A JSON-RPC conversation with goatload mcp over its stdin and stdout.</summary>
public sealed class McpSession : IDisposable
{
    private readonly Process _p;
    private int _id;

    public McpSession(Instance instance) => _p = Process.Start(instance.Start("mcp"))!;

    public async Task<JsonNode> RequestAsync(string method, object? @params = null)
    {
        var id = ++_id;
        await SendAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = JsonSerializer.SerializeToNode(@params ?? new { }) });
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        while (true)
        {
            var line = await _p.StandardOutput.ReadLineAsync(cts.Token) ?? throw new InvalidOperationException("mcp closed: " + _p.StandardError.ReadToEnd());
            var msg = JsonNode.Parse(line)!;
            if (msg["id"]?.GetValue<int>() == id) return msg["result"] ?? throw new InvalidOperationException(line);
        }
    }

    public Task NotifyAsync(string method) => SendAsync(new JsonObject { ["jsonrpc"] = "2.0", ["method"] = method });

    private async Task SendAsync(JsonObject msg)
    {
        await _p.StandardInput.WriteLineAsync(msg.ToJsonString());
        await _p.StandardInput.FlushAsync();
    }

    public async Task<JsonNode> InitializeAsync()
    {
        var init = await RequestAsync("initialize", new
        {
            protocolVersion = "2025-06-18",
            capabilities = new { },
            clientInfo = new { name = "test", version = "1" },
        });
        await NotifyAsync("notifications/initialized");
        return init;
    }

    public async Task<(bool Error, string Text)> CallAsync(string tool, object args)
    {
        var r = await RequestAsync("tools/call", new { name = tool, arguments = args });
        return (r["isError"]?.GetValue<bool>() == true, r["content"]![0]!["text"]!.GetValue<string>());
    }

    public void Dispose()
    {
        try { _p.StandardInput.Close(); if (!_p.WaitForExit(5000)) _p.Kill(); } catch { }
        _p.Dispose();
    }
}

public sealed class McpServerTests
{
    [Fact]
    public async Task Handshake_and_tools_list_is_the_catalog_without_private()
    {
        await using var instance = new Instance();
        using var mcp = new McpSession(instance);
        var init = await mcp.InitializeAsync();
        Assert.Equal("goatload", init["serverInfo"]!["name"]!.GetValue<string>());
        Assert.NotNull(init["capabilities"]!["tools"]);

        var tools = (await mcp.RequestAsync("tools/list"))["tools"]!.AsArray();
        Assert.Equal(Catalog.All.Where(c => c.ForMcp).Select(c => c.Tool).Order(), tools.Select(t => t!["name"]!.GetValue<string>()).Order());
        Assert.DoesNotContain(tools, t => t!["name"]!.GetValue<string>().StartsWith("private"));
        Assert.All(tools, t => Assert.Null(t!["inputSchema"]!["properties"]!["private"]));
        var remove = tools.Single(t => t!["name"]!.GetValue<string>() == "remove_download")!;
        Assert.True(remove["annotations"]!["destructiveHint"]!.GetValue<bool>());
        Assert.Equal(["id"], remove["inputSchema"]!["required"]!.AsArray().Select(n => n!.GetValue<string>()));
    }

    [Fact]
    public void Tools_are_built_from_the_catalog()
    {
        Assert.Equal(Catalog.All.Where(c => c.ForMcp).Select(c => c.Tool), Mcp.Tools().Select(t => t.Name));
        Assert.Equal(26, Mcp.Tools().Count);
    }

    [Fact]
    public void Command_line_help_lists_the_whole_catalog()
    {
        var help = Goatload.Cli.Cli.MainHelp();
        Assert.All(Catalog.All, c => Assert.Contains("  " + c.Name + " ", help));
    }

    [Fact]
    public void Tables_show_units()
    {
        var rows = new JsonArray(new JsonObject { ["id"] = 3, ["name"] = "a.iso", ["sizeBytes"] = 2048, ["speedBps"] = 0, ["progress"] = 12.5 });
        var text = Render.Table(rows, ["id", "name", "progress", "sizeBytes", "speedBps"]);
        Assert.Equal(["Id  Name   Progress  Size    Speed", "3   a.iso  12.5%     2.0 KB"], text.Split(Environment.NewLine));
        Assert.Equal("Nothing here.", Render.Table([], null));
    }
}

public sealed class CliEndToEndTests
{
    [Fact]
    public async Task The_command_line_and_mcp_drive_a_real_goatload()
    {
        await using var server = await TestServer.StartAsync();
        await using var g = new Instance();

        // Goatload isn't running: the first command starts it in the tray.
        var status = await g.JsonAsync("app status");
        Assert.Equal(typeof(Catalog).Assembly.GetName().Version!.ToString(3), status["version"]!.GetValue<string>());

        // A small file, to the end.
        var added = (await g.JsonAsync("add", server.Url("/cd").ToString(), "--name", "report.pdf"))[0]!;
        var id = added["id"]!.GetValue<long>();
        var clock = Stopwatch.StartNew();
        JsonNode shown;
        do
        {
            await Task.Delay(300);
            shown = await g.JsonAsync("show", id.ToString());
        } while (shown["status"]!.GetValue<string>() != "finished" && clock.Elapsed < TimeSpan.FromSeconds(30));
        Assert.Equal("finished", shown["status"]!.GetValue<string>());
        Assert.True(File.Exists(shown["path"]!.GetValue<string>()));
        Assert.Contains(id, (await g.JsonAsync("list", "--view", "finished")).AsArray().Select(r => r!["id"]!.GetValue<long>()));

        // Paused, resumed, paused, removed (only with --yes).
        var slow = (await g.JsonAsync("add", server.Url("/file/big.bin?kbps=100").ToString(), "--later"))[0]!["id"]!.GetValue<long>();
        Assert.Equal(0, (await g.RunAsync("resume", slow.ToString())).Code);
        Assert.Equal(0, (await g.RunAsync("pause", slow.ToString())).Code);
        Assert.Equal(2, (await g.RunAsync("remove", slow.ToString())).Code);
        var (code, text, _) = await g.RunAsync("remove", slow.ToString(), "--yes", "--delete-files");
        Assert.Equal(0, code);
        Assert.Contains("Removed", text);
        Assert.Equal(4, (await g.RunAsync("show", slow.ToString())).Code);

        // Settings, with the window's checks.
        Assert.Equal(0, (await g.RunAsync("settings", "set", "connections", "8")).Code);
        Assert.Equal("8", (await g.JsonAsync("settings", "get", "connections"))["value"]!.GetValue<string>());
        Assert.Equal(2, (await g.RunAsync("settings", "set", "connections", "99")).Code);
        Assert.Contains("download-root", (await g.RunAsync("settings", "list")).Out);

        // Grab: without --yes it only lists; with it each file is its own download, in a folder named after the page.
        var links = server.Url("/links").ToString();
        var before = (await g.JsonAsync("list")).AsArray().Count;
        var (grabCode, grabOut, _) = await g.RunAsync("grab", links);
        Assert.Equal(0, grabCode);
        Assert.Contains("two.zip", grabOut);
        Assert.Contains("--yes", grabOut);
        Assert.Equal(before, (await g.JsonAsync("list")).AsArray().Count);
        Assert.Equal(0, (await g.RunAsync("grab", links, "--only", ".zip", "--later", "--yes")).Code);
        var grabbed = (await g.JsonAsync("list")).AsArray();
        Assert.Equal(before + 1, grabbed.Count);
        Assert.Contains(grabbed, r => r!["name"]!.GetValue<string>() == "two.zip" && r["folder"]!.GetValue<string>() == Path.Combine(g.Downloads, "links"));

        // Private: the PIN prompt needs a terminal, so piped input is refused; the rest goes as the prompt would send it.
        Assert.Equal(2, (await g.RunAsync("private", "unlock")).Code);
        Assert.Equal(5, (await g.RunAsync("private", "sites")).Code);
        var vault = Path.Combine(g.Data, "vault");
        var setup = await g.PipeAsync(new JsonObject { ["name"] = "private setup", ["args"] = new JsonObject { ["folder"] = vault }, ["newPin"] = "2468" });
        var token = setup["result"]!["token"]!.GetValue<string>();
        var priv = await g.PipeAsync(new JsonObject
        {
            ["name"] = "add",
            ["token"] = token,
            ["args"] = new JsonObject { ["url"] = new JsonArray(server.Url("/cd").ToString()), ["private"] = true, ["later"] = true },
        });
        var privId = priv["result"]![0]!["id"]!.GetValue<long>();
        Assert.DoesNotContain(privId, (await g.JsonAsync("list")).AsArray().Select(r => r!["id"]!.GetValue<long>()));
        Assert.Equal(4, (await g.RunAsync("show", privId.ToString())).Code);

        // MCP: the same app, the same catalog, never the private download.
        using (var mcp = new McpSession(g))
        {
            await mcp.InitializeAsync();
            var (error, list) = await mcp.CallAsync("list_downloads", new { });
            Assert.False(error, list);
            var ids = JsonNode.Parse(list)!.AsArray().Select(r => r!["id"]!.GetValue<long>()).ToList();
            Assert.Contains(id, ids);
            Assert.DoesNotContain(privId, ids);
            Assert.True((await mcp.CallAsync("get_download", new { id = privId })).Error);
            Assert.True((await mcp.CallAsync("list_downloads", new { @private = true })).Error);
            Assert.True((await mcp.CallAsync("pause_all_downloads", new { })).Error is false);
            Assert.Equal("8", JsonNode.Parse((await mcp.CallAsync("get_setting", new { key = "connections" })).Text)!["value"]!.GetValue<string>());
        }

        Assert.Equal(0, (await g.RunAsync("app", "quit")).Code);
    }
}
