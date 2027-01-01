using System.Net;
using System.Net.Sockets;
using Goatload.Core.Downloads;
using Goatload.Core.Store;

namespace Goatload.Integration.Tests;

public sealed class ProbeTests : IAsyncLifetime
{
    private TestServer _s = null!;
    private readonly HttpClient _http = new();

    public async Task InitializeAsync() => _s = await TestServer.StartAsync();
    public async Task DisposeAsync() { _http.Dispose(); await _s.DisposeAsync(); }

    [Fact]
    public async Task ContentDisposition_GivesName() =>
        Assert.Equal("report final.pdf", (await Probe.GetAsync(_http, _s.Url("/cd"), null, default)).FileName);

    [Theory]
    [InlineData("/cd", "report final.pdf")]
    [InlineData("/redirect", "real.zip")]
    [InlineData("/loose", "my pack 1.1.zip")]
    public async Task Name_FromTheServer(string path, string expected) =>
        Assert.Equal(expected, await NamePicker.AskAsync(_http, _s.Url(path), TimeSpan.FromSeconds(10), browser: "a page title"));

    [Fact]
    public async Task RangeServer_GivesSize()
    {
        var r = await Probe.GetAsync(_http, _s.Url("/file/big.bin"), new RequestHeaders("a=b", "https://page.test/", "GoatTest/1"), default);
        Assert.Equal(67108864, r.Size);
        Assert.Null(r.FileName);
        var seen = _s.Requests.Last(q => q.Path == "/file/big.bin");
        Assert.Equal("bytes=0-0", seen.Range);
        Assert.Equal("a=b", seen.Cookie);
        Assert.Equal("GoatTest/1", seen.UserAgent);
    }

    [Fact]
    public async Task NoRangeServer_GivesSizeFromLength() =>
        Assert.Equal(67108864, (await Probe.GetAsync(_http, _s.Url("/norange/big.bin"), null, default)).Size);

    [Fact]
    public async Task Unreachable_ReturnsNulls()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        Assert.Equal(new ProbeResult(null, null), await Probe.GetAsync(_http, new Uri($"http://127.0.0.1:{port}/x"), null, default));
    }
}
