using Goatload.Core.Store;
using Goatload.Core.Video;

namespace Goatload.Integration.Tests;

public sealed class VideoJobRunnerTests : IAsyncLifetime
{
    private TestServer _s = null!;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "goatload-vid-" + Guid.NewGuid().ToString("N"));
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "goatload-vtmp-" + Guid.NewGuid().ToString("N"));

    public async Task InitializeAsync()
    {
        _s = await TestServer.StartAsync();
        _s.MapStatic("/hls", await HlsFixture.FolderAsync());
        Directory.CreateDirectory(_dir);
        Directory.CreateDirectory(_tmp);
    }

    public async Task DisposeAsync()
    {
        await _s.DisposeAsync();
        try { Directory.Delete(_dir, true); Directory.Delete(_tmp, true); } catch (IOException) { }
    }

    private VideoJobRunner Runner(string? ytDlp = null) => new(ytDlp ?? HlsFixture.YtDlp, HlsFixture.FfmpegDir, _tmp);

    private VideoRequest Req(params SniffedStream[] streams) =>
        new(_s.Url("/blank"), "clip", streams, [new BrowserCookie("127.0.0.1", true, "/", false, null, "sid", "1")], "GoatTest/1");

    private SniffedStream Hls => new(_s.Url("/hls/master.m3u8"), "hls", null);

    [Fact]
    public async Task UnsupportedPage_FallsBackToHls()
    {
        var r = await Runner().RunAsync(Req(Hls), _dir, "clip", null, _ => { }, default);
        var done = Assert.IsType<VideoResult.Done>(r);
        Assert.Equal(Path.Combine(_dir, "clip.mp4"), done.Path);
        var p = await HlsFixture.ProbeAsync(done.Path);
        Assert.Equal("h264", p.VideoCodec);
        Assert.Equal("aac", p.AudioCodec);
        Assert.Contains("mp4", p.Format);
        Assert.InRange(p.Duration, 5.5, 6.5);
        Assert.Equal(720, p.Height);
        var hls = _s.Requests.Where(q => q.Path.StartsWith("/hls/")).ToList();
        Assert.NotEmpty(hls);
        Assert.All(hls, q => Assert.Equal(_s.Url("/blank").AbsoluteUri, q.Referer));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_tmp));
        Assert.False(Directory.Exists(VideoJobRunner.WorkDir(_dir, "clip")));
    }

    [Fact]
    public async Task HeightChoice_Picks360()
    {
        var r = await Runner().RunAsync(Req(Hls), _dir, "small", 360, _ => { }, default);
        var p = await HlsFixture.ProbeAsync(Assert.IsType<VideoResult.Done>(r).Path);
        Assert.Equal(360, p.Height);
    }

    [Fact]
    public async Task Probe_ListsBothHeights()
    {
        var q = await Runner().ProbeAsync(Req(Hls), default);
        Assert.Equal(new int?[] { null, 720, 360 }, q.Select(x => x.Height));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_tmp));
    }

    [Fact]
    public async Task Probe_PageFetchFails_UsesStream()
    {
        var q = await Runner().ProbeAsync(Req(Hls) with { PageUrl = _s.Url("/forbidden") }, default);
        Assert.Equal(new int?[] { null, 720, 360 }, q.Select(x => x.Height));
    }

    [Fact]
    public async Task DirectFile_ReturnsFallbackToFile()
    {
        var file = new SniffedStream(_s.Url("/file/big.bin"), "file", 1000);
        var r = await Runner().RunAsync(Req(file), _dir, "f", null, _ => { }, default);
        var f = Assert.IsType<VideoResult.FallbackToFile>(r);
        Assert.Equal(file.Url, f.Url);
        Assert.Equal(_s.Url("/blank"), f.Referer);
    }

    [Fact]
    public async Task PageFetchFails_FallsBackToHls()
    {
        var req = Req(Hls) with { PageUrl = _s.Url("/forbidden") };
        var r = await Runner().RunAsync(req, _dir, "f403", null, _ => { }, default);
        Assert.IsType<VideoResult.Done>(r);
    }

    [Fact]
    public async Task PageFetchFails_NoStreams_ShowsPageError()
    {
        var req = Req() with { PageUrl = _s.Url("/forbidden") };
        var r = await Runner().RunAsync(req, _dir, "f403", null, _ => { }, default);
        Assert.Contains("403", Assert.IsType<VideoResult.Failed>(r).Message);
    }

    [Fact]
    public async Task ClickedFile_WinsOverHls()
    {
        var file = new SniffedStream(_s.Url("/file/big.bin"), "file", 1000, Clicked: true);
        var r = await Runner().RunAsync(Req(Hls, file), _dir, "c", null, _ => { }, default);
        Assert.Equal(file.Url, Assert.IsType<VideoResult.FallbackToFile>(r).Url);
    }

    [Fact]
    public async Task Cancel_KillsAndReturnsCanceled_ThenRerunCompletes()
    {
        _s.KbpsOverride = 8;
        using var cts = new CancellationTokenSource();
        var r = await Runner().RunAsync(Req(Hls), _dir, "cut", null, t => { if (t.DoneBytes > 0) cts.Cancel(); }, cts.Token);
        Assert.IsType<VideoResult.Canceled>(r);
        Assert.False(File.Exists(Path.Combine(_dir, "cut.mp4")));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_tmp));

        _s.KbpsOverride = null;
        var again = await Runner().RunAsync(Req(Hls), _dir, "cut", null, _ => { }, default);
        var p = await HlsFixture.ProbeAsync(Assert.IsType<VideoResult.Done>(again).Path);
        Assert.InRange(p.Duration, 5.5, 6.5);
    }

    [Fact]
    public async Task MissingYtDlp_Fails()
    {
        var r = await Runner(Path.Combine(_tmp, "nope", "yt-dlp.exe")).RunAsync(Req(Hls), _dir, "x", null, _ => { }, default);
        Assert.Equal("yt-dlp not found", Assert.IsType<VideoResult.Failed>(r).Message);
        var q = await Runner(Path.Combine(_tmp, "nope", "yt-dlp.exe")).ProbeAsync(Req(Hls), default);
        Assert.Single(q);
    }
}
