using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Goatload.Core.Aria2;

namespace Goatload.Core.Tests;

public sealed class Aria2ClientTests
{
    private sealed class FakeHandler(Func<JsonNode, string> respond) : HttpMessageHandler
    {
        public List<JsonNode> Bodies { get; } = [];
        public List<Uri> Uris { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!;
            Bodies.Add(body);
            Uris.Add(request.RequestUri!);
            var resultJson = respond(body);
            var text = $"{{\"jsonrpc\":\"2.0\",\"id\":{body["id"]!.ToJsonString()},{resultJson}}}";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
        }
    }

    private static (Aria2Client, FakeHandler) Make(Func<JsonNode, string> respond)
    {
        var h = new FakeHandler(respond);
        return (new Aria2Client(new HttpClient(h), 6800, "s3cret"), h);
    }

    private const string StatusJson = """
        {"gid":"2089b05ecca3d829","status":"active","totalLength":"1048576","completedLength":"524288","downloadSpeed":"1000",
         "uploadLength":"0","uploadSpeed":"0","connections":"16","bitfield":"f0","numPieces":"8","seeder":"false","followedBy":["aa"]}
        """;

    [Fact]
    public async Task AddUri_SendsTokenFirstParam()
    {
        var (c, h) = Make(_ => "\"result\":\"2089b05ecca3d829\"");
        var gid = await c.AddUriAsync(["https://x.test/a.zip"], new Dictionary<string, object> { ["dir"] = @"C:\d", ["header"] = new[] { "Cookie: a=b" } });
        Assert.Equal("2089b05ecca3d829", gid);
        Assert.Equal("http://127.0.0.1:6800/jsonrpc", h.Uris[0].ToString());
        var body = h.Bodies[0].AsObject();
        body.Remove("id");
        var expected = JsonNode.Parse("""{"jsonrpc":"2.0","method":"aria2.addUri","params":["token:s3cret",["https://x.test/a.zip"],{"dir":"C:\\d","header":["Cookie: a=b"]}]}""");
        Assert.True(JsonNode.DeepEquals(expected, body), body.ToJsonString());
    }

    [Fact]
    public async Task TellStatus_ParsesStringNumbers()
    {
        var (c, h) = Make(_ => "\"result\":" + StatusJson);
        var s = await c.TellStatusAsync("2089b05ecca3d829");
        Assert.Equal("aria2.tellStatus", h.Bodies[0]["method"]!.GetValue<string>());
        Assert.Equal(1048576, s.TotalLength);
        Assert.Equal(524288, s.CompletedLength);
        Assert.Equal(16, s.Connections);
        Assert.Equal(8, s.NumPieces);
        Assert.Equal("f0", s.Bitfield);
        Assert.False(s.Seeder);
        Assert.Null(s.ErrorCode);
        Assert.Equal(["aa"], s.FollowedBy);
    }

    [Fact]
    public async Task TellStatus_MissingFields_AreZeroOrNull()
    {
        var (c, _) = Make(_ => "\"result\":{\"gid\":\"g\",\"status\":\"waiting\"}");
        var s = await c.TellStatusAsync("g");
        Assert.Equal(0, s.TotalLength);
        Assert.Null(s.Bitfield);
        Assert.Empty(s.FollowedBy);
    }

    [Fact]
    public async Task TellStatus_ParsesTorrentName()
    {
        var (c, h) = Make(_ => """
            "result":{"gid":"g","status":"active","bittorrent":{"info":{"name":"Cool Album"}}}
            """);
        var s = await c.TellStatusAsync("g");
        Assert.Equal("Cool Album", s.TorrentName);
        Assert.Contains("bittorrent", h.Bodies[0]["params"]!.AsArray().Last()!.AsArray().Select(k => k!.GetValue<string>()));
    }

    [Fact]
    public async Task TellAll_UsesOneMulticall_AndFlattens()
    {
        var (c, h) = Make(_ => """
            "result":[[[{"gid":"a","status":"active"}]],[[{"gid":"b","status":"waiting"},{"gid":"c","status":"paused"}]],[[{"gid":"d","status":"complete"}]]]
            """);
        var all = await c.TellAllAsync();
        Assert.Single(h.Bodies);
        Assert.Equal("system.multicall", h.Bodies[0]["method"]!.GetValue<string>());
        var calls = h.Bodies[0]["params"]![0]!.AsArray();
        Assert.Equal(["aria2.tellActive", "aria2.tellWaiting", "aria2.tellStopped"], calls.Select(x => x!["methodName"]!.GetValue<string>()));
        Assert.Equal("token:s3cret", calls[1]!["params"]![0]!.GetValue<string>());
        Assert.Equal(["a", "b", "c", "d"], all.Select(s => s.Gid));
    }

    [Fact]
    public async Task ErrorResponse_ThrowsAria2Exception()
    {
        var (c, _) = Make(_ => "\"error\":{\"code\":1,\"message\":\"Unauthorized\"}");
        var e = await Assert.ThrowsAsync<Aria2Exception>(() => c.GetVersionAsync());
        Assert.Equal(1, e.Code);
        Assert.Equal("Unauthorized", e.Message);
    }

    [Fact]
    public async Task Pause_UsesForcePause()
    {
        var (c, h) = Make(_ => "\"result\":\"g\"");
        await c.PauseAsync("g");
        await c.RemoveAsync("g");
        Assert.Equal("aria2.forcePause", h.Bodies[0]["method"]!.GetValue<string>());
        Assert.Equal("aria2.forceRemove", h.Bodies[1]["method"]!.GetValue<string>());
        Assert.Equal("g", h.Bodies[0]["params"]![1]!.GetValue<string>());
    }

    [Fact]
    public async Task GetFiles_Parses()
    {
        var (c, _) = Make(_ => """
            "result":[{"index":"1","path":"C:/d/a.bin","length":"100","completedLength":"50","selected":"true","uris":[]}]
            """);
        var f = Assert.Single(await c.GetFilesAsync("g"));
        Assert.Equal(new Aria2File(1, "C:/d/a.bin", 100, 50, true), f);
    }
}
