using System.Text.Json;
using System.Text.Json.Nodes;
using Goatload.Core.Commands;
using Goatload.Core.Store;
using Goatload.Core.Tests.Fakes;

namespace Goatload.Core.Tests;

public sealed class CommandRunnerTests : IDisposable
{
    private readonly FakeHost _host = new();
    private readonly ManualTime _time = new();
    private readonly CommandRunner _run;

    public CommandRunnerTests() => _run = new CommandRunner(_host, _time);

    public void Dispose() => _host.Dispose();

    private sealed record Reply(bool Ok, int Code, string? Error, JsonNode? Result);

    private async Task<Reply> Run(string name, object? args = null, string? token = null, string? pin = null, string? newPin = null, bool mcp = false)
    {
        var msg = new JsonObject { ["type"] = "cmd", ["name"] = name, ["args"] = JsonSerializer.SerializeToNode(args ?? new { }) };
        if (token != null) msg["token"] = token;
        if (pin != null) msg["pin"] = pin;
        if (newPin != null) msg["newPin"] = newPin;
        if (mcp) msg["surface"] = "mcp";
        var reply = JsonNode.Parse(await _run.RunAsync(JsonSerializer.SerializeToElement(msg)))!;
        return new Reply(reply["ok"]!.GetValue<bool>(), reply["code"]?.GetValue<int>() ?? 0, reply["error"]?.GetValue<string>(), reply["result"]);
    }

    private async Task<JsonNode> Ok(string name, object? args = null, string? token = null, string? pin = null, string? newPin = null, bool mcp = false)
    {
        var r = await Run(name, args, token, pin, newPin, mcp);
        Assert.True(r.Ok, r.Error);
        return r.Result!;
    }

    private async Task<string> UnlockAsync(string pin = "2468")
    {
        if (_host.PrivateConfig == null) _host.SetUpPrivate(pin, "secret.test");
        return (await Ok("private unlock", pin: pin))["token"]!.GetValue<string>();
    }

    private static long[] Ids(JsonNode list) => [.. list.AsArray().Select(n => n!["id"]!.GetValue<long>())];

    [Fact]
    public void Every_catalog_command_has_a_handler_and_nothing_else_does()
    {
        Assert.Equal(Catalog.All.Select(c => c.Name).Order(), _run.Handled.Order());
    }

    [Fact]
    public async Task Unknown_commands_and_arguments_are_usage_errors()
    {
        Assert.Equal(2, (await Run("fly")).Code);
        Assert.Equal(2, (await Run("pause", new { id = 1, hard = true })).Code);
        Assert.Equal(4, (await Run("pause", new { id = 99 })).Code);
    }

    [Fact]
    public async Task Add_list_pause_resume_show_remove()
    {
        var added = await Ok("add", new { url = new[] { "https://files.test/a.zip", "https://files.test/b.pdf" }, later = true });
        var ids = Ids(added);
        Assert.Equal(2, ids.Length);
        Assert.Equal("paused", added[0]!["status"]!.GetValue<string>());
        Assert.Equal(_host.Settings.FolderFor(Files.Category.Compressed), added[0]!["folder"]!.GetValue<string>());

        Assert.Equal(ids.Reverse(), Ids(await Ok("list")));
        Assert.Equal([ids[1]], Ids(await Ok("list", new { view = "documents" })));

        await Ok("resume", new { id = ids[0] });
        Assert.Equal(DownloadStatus.Queued, _host.Store.Get(ids[0])!.Status);
        await Ok("pause", new { id = ids[0] });
        Assert.Equal(DownloadStatus.Paused, _host.Store.Get(ids[0])!.Status);

        var shown = await Ok("show", new { id = ids[0] });
        Assert.Equal("a.zip", shown["name"]!.GetValue<string>());
        Assert.NotNull(shown["log"]);

        await Ok("remove", new { id = ids[0] });
        Assert.Null(_host.Store.Get(ids[0]));
    }

    [Fact]
    public async Task Pause_resume_and_remove_take_several_ids()
    {
        var ids = Ids(await Ok("add", new { url = new[] { "https://files.test/a.zip", "https://files.test/b.zip", "https://files.test/c.zip" }, later = true }));

        Assert.Contains($"{ids[0]}, {ids[1]} and {ids[2]}", (await Ok("resume", new { id = ids }))["message"]!.GetValue<string>());
        Assert.All(ids, id => Assert.Equal(DownloadStatus.Queued, _host.Store.Get(id)!.Status));
        await Ok("pause", new { id = new[] { ids[0], ids[2] } });
        Assert.Equal([DownloadStatus.Paused, DownloadStatus.Queued, DownloadStatus.Paused], ids.Select(id => _host.Store.Get(id)!.Status));

        // One missing id and nothing is done.
        Assert.Equal(4, (await Run("remove", new { id = new[] { ids[0], 99 } })).Code);
        Assert.NotNull(_host.Store.Get(ids[0]));

        await Ok("remove", new { id = new[] { ids[0], ids[1] } });
        Assert.Null(_host.Store.Get(ids[0]));
        Assert.Null(_host.Store.Get(ids[1]));
        Assert.NotNull(_host.Store.Get(ids[2]));
    }

    [Fact]
    public async Task Add_checks_links_and_folders()
    {
        Assert.Equal(2, (await Run("add", new { url = new[] { "file:///c:/x" } })).Code);
        Assert.Equal(2, (await Run("add", new { url = new[] { "https://a.test/x" }, folder = "relative" })).Code);
        Assert.Equal(2, (await Run("add", new { url = new[] { "https://a.test/x", "https://a.test/y" }, name = "one.bin" })).Code);
        var r = await Ok("add", new { url = new[] { "https://a.test/x" }, name = "mine.iso", folder = Path.Combine(_host.Root, "isos"), later = true });
        Assert.Equal("mine.iso", r[0]!["name"]!.GetValue<string>());
        Assert.Equal(Path.Combine(_host.Root, "isos"), r[0]!["folder"]!.GetValue<string>());
    }

    [Fact]
    public async Task Private_downloads_do_not_exist_without_unlock()
    {
        var token = await UnlockAsync();
        var priv = Ids(await Ok("add", new { url = new[] { "https://a.test/p.bin" }, @private = true, later = true }, token))[0];
        var pub = Ids(await Ok("add", new { url = new[] { "https://a.test/q.bin" }, later = true }))[0];
        Assert.True(_host.Store.Get(priv)!.IsPrivate);
        Assert.Equal(_host.PrivateFolder, _host.Store.Get(priv)!.Dir);

        Assert.Equal([pub], Ids(await Ok("list")));
        Assert.Equal(4, (await Run("show", new { id = priv })).Code);
        Assert.Equal(4, (await Run("pause", new { id = priv })).Code);
        Assert.Equal(4, (await Run("remove", new { id = priv })).Code);
        Assert.Equal(5, (await Run("list", new { @private = true })).Code);
        Assert.Equal(5, (await Run("add", new { url = new[] { "https://a.test/r" }, @private = true })).Code);
        Assert.Equal(1, (await Ok("app status"))["views"]!["All"]!.GetValue<int>());

        // With the token: only in the private list, never in the public one.
        Assert.Equal([priv], Ids(await Ok("list", new { @private = true }, token)));
        Assert.Equal([pub], Ids(await Ok("list", null, token)));
        Assert.Equal("p.bin", (await Ok("show", new { id = priv }, token))["name"]!.GetValue<string>());

        // A wrong or stale token is no token.
        Assert.Equal(4, (await Run("show", new { id = priv }, "00")).Code);
        _time.Advance(TimeSpan.FromMinutes(6));
        Assert.Equal(4, (await Run("show", new { id = priv }, token)).Code);
    }

    [Fact]
    public async Task Private_sites_follow_the_list_and_never_go_public()
    {
        _host.SetUpPrivate("2468", "secret.test");
        var mcp = await Run("add", new { url = new[] { "https://cdn.secret.test/v.mp4" } }, mcp: true);
        Assert.False(mcp.Ok);
        Assert.DoesNotContain("private", mcp.Error!, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(5, (await Run("add", new { url = new[] { "https://cdn.secret.test/v.mp4" } })).Code);
        Assert.False((await Run("video add", new { url = "https://www.secret.test/watch/1" }, mcp: true)).Ok);
        Assert.Empty(_host.Store.ListAll());

        var token = await UnlockAsync();
        var id = Ids(await Ok("add", new { url = new[] { "https://cdn.secret.test/v.mp4" }, later = true }, token))[0];
        Assert.True(_host.Store.Get(id)!.IsPrivate);
    }

    [Fact]
    public async Task Private_commands_need_unlock_and_pins_need_the_prompt()
    {
        Assert.Equal(5, (await Run("private sites")).Code);
        Assert.Equal(1, (await Run("private unlock", pin: "1234")).Code); // not set up
        _host.SetUpPrivate("2468");
        Assert.Equal(2, (await Run("private unlock")).Code); // no PIN given
        Assert.False((await Ok("private status"))["unlocked"]!.GetValue<bool>());
        var token = await UnlockAsync();
        Assert.True((await Ok("private status", token: token))["unlocked"]!.GetValue<bool>());
        await Ok("private lock", token: token);
        Assert.Equal(5, (await Run("private sites", token: token)).Code);
    }

    [Fact]
    public async Task Five_wrong_pins_lock_unlock_out_for_a_while()
    {
        _host.SetUpPrivate("2468");
        for (var i = 0; i < CommandRunner.MaxPinTries; i++) Assert.False((await Run("private unlock", pin: "0000")).Ok);
        var locked = await Run("private unlock", pin: "2468");
        Assert.False(locked.Ok);
        Assert.Contains("Too many", locked.Error);
        _time.Advance(CommandRunner.Lockout);
        await Ok("private unlock", pin: "2468");
    }

    [Fact]
    public async Task Private_setup_sites_folder_pin_and_reset()
    {
        var folder = _host.PrivateFolder;
        Assert.Equal(2, (await Run("private setup", new { folder }, newPin: "12")).Code);
        Assert.Equal(2, (await Run("private setup", new { folder = _host.Settings.DownloadRoot }, newPin: "1234")).Code);
        var token = (await Ok("private setup", new { folder, sites = new[] { "www.Secret.test" } }, newPin: "1234"))["token"]!.GetValue<string>();
        Assert.Equal(["secret.test"], _host.PrivateConfig!.Sites);
        Assert.Equal(1, (await Run("private setup", new { folder }, newPin: "1234")).Code);

        await Ok("private sites add", new { site = new[] { "other.test", "secret.test" } }, token);
        Assert.Equal(["secret.test", "other.test"], _host.PrivateConfig!.Sites);
        await Ok("private sites remove", new { site = new[] { "secret.test" } }, token);
        Assert.Equal(["other.test"], _host.PrivateConfig!.Sites);
        Assert.Equal(2, (await Run("private sites add", new { site = new[] { "not a site" } }, token)).Code);

        var moved = Path.Combine(_host.Root, "vault2");
        Assert.Equal(moved, (await Ok("private folder", new { path = moved }, token))["folder"]!.GetValue<string>());

        Assert.False((await Run("private pin", token: token, pin: "9999", newPin: "5555")).Ok);
        await Ok("private pin", token: token, pin: "1234", newPin: "5555");
        Assert.True(_host.PrivateConfig!.Pin.Verify("5555"));

        var id = Ids(await Ok("add", new { url = new[] { "https://a.test/p" }, @private = true, later = true }, token))[0];
        await Ok("private reset-pin", newPin: "7777");
        Assert.Null(_host.Store.Get(id));
        Assert.True(_host.PrivateConfig!.Pin.Verify("7777"));
    }

    [Fact]
    public async Task Mark_private_moves_a_public_download()
    {
        var token = await UnlockAsync();
        var id = Ids(await Ok("add", new { url = new[] { "https://a.test/m.bin" }, later = true }))[0];
        Assert.Equal(5, (await Run("private mark", new { id })).Code);
        await Ok("private mark", new { id }, token);
        Assert.True(_host.Store.Get(id)!.IsPrivate);
        Assert.Equal(4, (await Run("show", new { id })).Code);
    }

    [Fact]
    public async Task Settings_set_checks_and_reaches_the_engine()
    {
        Assert.Contains((await Ok("settings list")).AsArray(), n => n!["key"]!.GetValue<string>() == "bt-port");
        await Ok("settings set", new { key = "connections", value = "4" });
        Assert.Equal(4, _host.Settings.Connections);
        Assert.Equal(4, Assert.Single(_host.EngineApplied).Connections);
        Assert.Equal("4", (await Ok("settings get", new { key = "connections" }))["value"]!.GetValue<string>());

        Assert.Equal(2, (await Run("settings set", new { key = "connections", value = "40" })).Code);
        Assert.Equal(2, (await Run("settings set", new { key = "nope", value = "1" })).Code);

        await Ok("settings set", new { key = "bt-port", value = "6881" });
        Assert.Equal(1, _host.EngineRestarts);

        await Ok("settings set", new { key = "start-with-windows", value = "on" });
        Assert.Equal("on", (await Ok("settings get", new { key = "start-with-windows" }))["value"]!.GetValue<string>());

        // A download folder may never take in the private folder.
        _host.SetUpPrivate("2468");
        Assert.Equal(2, (await Run("settings set", new { key = "download-root", value = _host.Root })).Code);
    }

    [Fact]
    public async Task Torrent_file_add_files_start()
    {
        var file = Path.Combine(_host.Root, "t.torrent");
        File.WriteAllBytes(file, FakeAria2.Torrent("0123456789abcdef0123456789abcdef01234567"));
        var added = await Ok("torrent add", new { source = file });
        var id = added["id"]!.GetValue<long>();
        Assert.Equal("picking-files", added["status"]!.GetValue<string>());

        var files = (await Ok("torrent files", new { id })).AsArray();
        Assert.Equal([1, 2], files.Select(f => f!["index"]!.GetValue<int>()));

        Assert.Equal(2, (await Run("torrent start", new { id, files = new[] { "9" } })).Code);
        await Ok("torrent start", new { id, files = new[] { "2" }, later = true });
        var r = _host.Store.Get(id)!;
        Assert.Equal("2", r.SelectedFiles);
        Assert.Equal(DownloadStatus.Paused, r.Status);
        Assert.Equal(1, (await Run("torrent files", new { id })).Code);

        Assert.Equal(2, (await Run("torrent add", new { source = "not-a-path.torrent" })).Code);
    }

    [Fact]
    public async Task App_and_link_commands_reach_the_host()
    {
        await Ok("app open");
        await Ok("app quit");
        Assert.Equal("none", (await Ok("torrent links"))["state"]!.GetValue<string>());
        await Ok("torrent claim-links");
        Assert.Equal("goatload", (await Ok("torrent links"))["state"]!.GetValue<string>());
        Assert.Equal(["show", "quit", "associations"], _host.Calls);
        Assert.All((await Ok("extension status")).AsArray(), b => Assert.False(b!["registered"]!.GetValue<bool>()));
    }
}
