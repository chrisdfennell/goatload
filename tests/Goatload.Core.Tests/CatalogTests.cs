using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Goatload.Core.Commands;

namespace Goatload.Core.Tests;

public sealed class CatalogTests
{
    [Fact]
    public void Names_and_tool_names_are_unique_and_plain()
    {
        Assert.Equal(Catalog.All.Count, Catalog.All.Select(c => c.Name).Distinct().Count());
        Assert.Equal(Catalog.All.Count, Catalog.All.Select(c => c.Tool).Distinct().Count());
        Assert.All(Catalog.All, c => Assert.Matches("^[a-z]+(-[a-z]+)*( [a-z]+(-[a-z]+)*){0,2}$", c.Name));
        Assert.All(Catalog.All, c => Assert.Matches("^[a-z]+(_[a-z]+)*$", c.Tool));
        Assert.All(Catalog.All, c => Assert.False(string.IsNullOrWhiteSpace(c.Summary)));
        Assert.All(Catalog.All.SelectMany(c => c.Args), a => Assert.Matches("^[a-z]+(-[a-z]+)*$", a.Name));
    }

    [Fact]
    public void Private_commands_and_args_never_reach_mcp()
    {
        Assert.All(Catalog.All.Where(c => c.Name.StartsWith("private ")), c => Assert.False(c.ForMcp));
        Assert.All(Catalog.All.Where(c => c.ForMcp), c => Assert.DoesNotContain(c.McpArgs, a => a.PrivateOnly));
        Assert.Contains(Catalog.All, c => c.Name == "add" && c.Args.Any(a => a is { Name: "private", PrivateOnly: true }));
        Assert.False(Catalog.Find("open")!.ForMcp); // opening a downloaded file can run it
    }

    [Fact]
    public void Only_the_last_positional_takes_a_list()
    {
        foreach (var c in Catalog.All)
        {
            var pos = c.Args.Where(a => a.Positional).ToList();
            Assert.All(pos.SkipLast(1), a => Assert.True(a.Type is not (ArgType.List or ArgType.IntList)));
        }
    }

    [Fact]
    public void Resolve_takes_the_longest_command_name()
    {
        Assert.Equal(("torrent start", 2), Resolve("torrent", "start", "5"));
        Assert.Equal(("add", 1), Resolve("add", "https://x.test/a"));
        Assert.Equal(("private sites add", 3), Resolve("private", "sites", "add", "a.test"));
        Assert.Equal(("private sites", 2), Resolve("private", "sites"));
        Assert.Null(Catalog.Resolve(["nope"]).Command);
        Assert.Null(Catalog.Resolve(["torrent"]).Command);
    }

    private static (string, int)? Resolve(params string[] argv)
    {
        var (c, used) = Catalog.Resolve(argv);
        return c == null ? null : (c.Name, used);
    }

    [Fact]
    public void Groups_list_their_commands()
    {
        Assert.Contains(Catalog.Group("torrent"), c => c.Name == "torrent start");
        Assert.Empty(Catalog.Group("nope"));
        Assert.Contains("video", Catalog.Groups);
    }
}

public sealed class ArgsTests
{
    private static CommandDef Cmd(string name) => Catalog.Find(name)!;

    [Fact]
    public void Argv_positionals_options_and_flags()
    {
        var o = Args.FromArgv(Cmd("torrent start"), ["5", "--files", "1,3", "--files=7", "--folder", @"D:\T", "--later"]);
        Assert.Equal(5, o["id"]!.GetValue<long>());
        Assert.Equal(["1", "3", "7"], o["files"]!.AsArray().Select(n => n!.GetValue<string>()));
        Assert.Equal(@"D:\T", o["folder"]!.GetValue<string>());
        Assert.True(o["later"]!.GetValue<bool>());
    }

    [Fact]
    public void Argv_last_list_positional_takes_the_rest()
    {
        var o = Args.FromArgv(Cmd("add"), ["https://a.test/1", "https://a.test/2", "--category", "video"]);
        Assert.Equal(2, o["url"]!.AsArray().Count);
        Assert.Equal("video", o["category"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("pause")] // missing id
    [InlineData("pause", "x")] // not a number
    [InlineData("show", "1", "2")] // extra positional
    [InlineData("pause", "1", "x")] // one of several not a number
    [InlineData("pause", "1", "--bogus")]
    [InlineData("add", "https://a.test", "--folder")] // option without a value
    [InlineData("list", "--view", "nowhere")] // not a choice
    public void Argv_errors_are_usage_errors(params string[] argv)
    {
        var (c, used) = Catalog.Resolve(argv);
        var e = Assert.Throws<CommandException>(() => Args.FromArgv(c!, argv[used..]));
        Assert.Equal(CommandError.Usage, e.Code);
    }

    [Fact]
    public void Pause_resume_and_remove_take_several_ids()
    {
        foreach (var name in new[] { "pause", "resume", "remove" })
        {
            Assert.Equal([3L, 4L, 7L], Args.FromJson(Cmd(name), JsonSerializer.SerializeToElement(Args.FromArgv(Cmd(name), ["3", "4", "7"]))).Ints("id"));
            Assert.Equal([3L, 4L], Args.FromJson(Cmd(name), Parse("""{"id":[3,"4"]}""")).Ints("id"));
            Assert.Equal([3L, 4L], Args.FromJson(Cmd(name), Parse("""{"id":"3,4"}""")).Ints("id"));
            Assert.Equal([5L], Args.FromJson(Cmd(name), Parse("""{"id":5}""")).Ints("id")); // one id, as before
            Assert.Equal(CommandError.Usage, Assert.Throws<CommandException>(() => Args.FromJson(Cmd(name), Parse("""{"id":[]}"""))).Code);
            Assert.Equal(CommandError.Usage, Assert.Throws<CommandException>(() => Args.FromJson(Cmd(name), Parse("""{"id":[1.5]}"""))).Code);
        }
        Assert.Equal("goatload pause <id>...", Args.Usage(Cmd("pause")));
    }

    [Fact]
    public void Json_is_checked_against_the_catalog()
    {
        var a = Args.FromJson(Cmd("torrent start"), Parse("""{"id":5,"files":[1,"3"],"later":true}"""));
        Assert.Equal(5, a.Int("id"));
        Assert.Equal(["1", "3"], a.List("files"));
        Assert.True(a.Flag("later"));
        Assert.Null(a.Text("folder"));

        Assert.Equal(["1", "2"], Args.FromJson(Cmd("torrent start"), Parse("""{"id":5,"files":"1, 2"}""")).List("files"));
        Assert.Equal(CommandError.Usage, Assert.Throws<CommandException>(() => Args.FromJson(Cmd("pause"), Parse("{}"))).Code);
        Assert.Equal(CommandError.Usage, Assert.Throws<CommandException>(() => Args.FromJson(Cmd("pause"), Parse("""{"id":"x"}"""))).Code);
        Assert.Equal(CommandError.Usage, Assert.Throws<CommandException>(() => Args.FromJson(Cmd("pause"), Parse("""{"id":1,"what":2}"""))).Code);
        Assert.Equal(CommandError.Usage, Assert.Throws<CommandException>(() => Args.FromJson(Cmd("list"), Parse("""{"view":"nowhere"}"""))).Code);
        // Choices match whatever the case; the catalog's spelling comes back.
        Assert.Equal("Finished", Args.FromJson(Cmd("list"), Parse("""{"view":"finished"}""")).Text("view"));
    }

    [Fact]
    public void Links_keep_their_commas()
    {
        const string url = "https://a.test/get?ids=1,2,3";
        Assert.Equal([url], Args.FromJson(Cmd("add"), Parse($$"""{"url":["{{url}}"]}""")).List("url"));
        Assert.Equal([url], Args.FromJson(Cmd("add"), Parse($$"""{"url":"{{url}}"}""")).List("url"));
        Assert.Equal([url], Args.FromArgv(Cmd("add"), [url])["url"]!.AsArray().Select(n => n!.GetValue<string>()));
    }

    [Fact]
    public void Usage_line_shows_positionals_and_options()
    {
        Assert.Equal("goatload torrent start <id> [--files <list>] [--folder <path>] [--later] [--private]", Args.Usage(Cmd("torrent start")));
    }

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement.Clone();
}
