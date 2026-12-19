using Goatload.Core.Ipc;

namespace Goatload.Core.Tests;

public sealed class ArgRouterTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "goatload-ar-" + Guid.NewGuid().ToString("N"));
    private readonly string _torrent;

    public ArgRouterTests()
    {
        Directory.CreateDirectory(_dir);
        _torrent = Path.Combine(_dir, "a.TORRENT");
        File.WriteAllText(_torrent, "d");
    }

    public void Dispose() => Directory.Delete(_dir, true);

    [Theory]
    [InlineData("magnet:?xt=urn:btih:0123456789abcdef0123456789abcdef01234567&dn=x")]
    [InlineData("MAGNET:?dn=x&xt=urn:btmh:1220abcd")]
    public void Magnet_IsMagnet(string m) => Assert.Equal((ArgKind.Magnet, m), ArgRouter.Classify([m]));

    [Theory]
    [InlineData("magnet:")]
    [InlineData("magnet:?dn=nothing")]
    [InlineData("https://example.com/a.torrent")]
    public void NotATorrentThing_IsNone(string a) => Assert.Equal(ArgKind.None, ArgRouter.Classify([a]).Kind);

    [Fact]
    public void ExistingTorrentPath_IsTorrentFile() => Assert.Equal((ArgKind.TorrentFile, _torrent), ArgRouter.Classify([_torrent]));

    [Fact]
    public void MissingTorrentPath_IsNone() => Assert.Equal(ArgKind.None, ArgRouter.Classify([Path.Combine(_dir, "no.torrent")]).Kind);

    [Fact]
    public void QuitAndTray()
    {
        Assert.Equal(ArgKind.Quit, ArgRouter.Classify(["--quit"]).Kind);
        Assert.Equal(ArgKind.Tray, ArgRouter.Classify(["--tray"]).Kind);
        Assert.Equal(ArgKind.None, ArgRouter.Classify([]).Kind);
    }

    [Fact]
    public void Absolutize_FixesRelativeTorrentPaths()
    {
        var old = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(_dir);
        try { Assert.Equal([Path.GetFullPath("a.TORRENT"), "--tray"], ArgRouter.Absolutize(["a.TORRENT", "--tray"])); }
        finally { Directory.SetCurrentDirectory(old); }
    }
}
