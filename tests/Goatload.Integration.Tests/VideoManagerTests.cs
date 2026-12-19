using Goatload.Core.Downloads;
using Goatload.Core.Store;
using Goatload.Core.Video;

namespace Goatload.Integration.Tests;

public sealed class VideoManagerTests : IAsyncLifetime
{
    private Harness _h = null!;
    private string VideoDir => Path.Combine(_h.Root, "Video");

    public async Task InitializeAsync()
    {
        _h = await Harness.StartAsync();
        _h.Server.MapStatic("/hls", await HlsFixture.FolderAsync());
    }

    public async Task DisposeAsync()
    {
        await _h.Manager.StopVideosAsync();
        await _h.DisposeAsync();
    }

    private VideoRequest Req(string? title = "clip", params SniffedStream[] streams) =>
        new(_h.Server.Url("/blank"), title, streams.Length == 0 ? [new SniffedStream(_h.Server.Url("/hls/master.m3u8"), "hls", null)] : streams,
            [new BrowserCookie("127.0.0.1", true, "/", false, null, "sid", "v1")], "GoatTest/1");

    private async Task<DownloadRecord> WaitAsync(long id, Func<DownloadRecord, bool> until, int seconds = 120) => await _h.WaitAsync(id, until, seconds);

    private static bool Ended(DownloadRecord r) => r.Status is DownloadStatus.Finished or DownloadStatus.Failed;

    [Fact]
    public async Task AddVideo_Finishes()
    {
        var r = await _h.Manager.AddVideoAsync(Req(), "clip.mp4", VideoDir, null, start: true);
        Assert.Equal(DownloadKind.Video, r.Kind);
        Assert.Equal(Goatload.Core.Files.Category.Video, r.Category);
        var done = await WaitAsync(r.Id, Ended);
        Assert.Equal(DownloadStatus.Finished, done.Status);
        Assert.True(File.Exists(done.FullPath));
        Assert.Equal("clip.mp4", done.FileName);
        Assert.Null(done.Headers);
        Assert.Equal(new FileInfo(done.FullPath).Length, done.TotalBytes);
        Assert.False(Directory.Exists(Path.Combine(VideoDir, ".goatload")));
    }

    [Fact]
    public async Task PauseDuringJoin_ResumeFinishes()
    {
        var r = await _h.Manager.AddVideoAsync(Req(), "join.mp4", VideoDir, null, start: true);
        var deadline = DateTime.UtcNow.AddSeconds(120);
        DownloadRecord now;
        while ((now = _h.Get(r.Id)).Status != DownloadStatus.Joining)
        {
            Assert.False(Ended(now), $"ended as {now.Status} ({now.Error}) before the join step was seen");
            Assert.True(DateTime.UtcNow < deadline, "never reached the join step");
            await Task.Delay(5);
        }
        await _h.Manager.PauseAsync(r.Id);
        Assert.Equal(DownloadStatus.Paused, _h.Get(r.Id).Status);
        var path = Path.Combine(VideoDir, "join.mp4");
        if (File.Exists(path)) Assert.InRange((await HlsFixture.ProbeAsync(path)).Duration, 5.5, 6.5); // only ever a complete file

        await _h.Manager.ResumeAsync(r.Id);
        var done = await WaitAsync(r.Id, Ended);
        Assert.Equal(DownloadStatus.Finished, done.Status);
        Assert.Equal("join.mp4", done.FileName);
        var p = await HlsFixture.ProbeAsync(done.FullPath);
        Assert.InRange(p.Duration, 5.5, 6.5);
        Assert.Contains("mp4", p.Format);
    }

    [Fact]
    public async Task UglyTitle_GivesValidUniqueName()
    {
        var req = Req("a:b?c|d 🐐 " + new string('x', 300));
        var name = DownloadManager.DefaultVideoName(req);
        var a = await _h.Manager.AddVideoAsync(req, name, VideoDir, null, start: false);
        var b = await _h.Manager.AddVideoAsync(req, name, VideoDir, null, start: false);
        Assert.NotEqual(a.FileName, b.FileName);
        foreach (var n in new[] { a.FileName, b.FileName })
        {
            Assert.EndsWith(".mp4", n);
            Assert.Equal(-1, n.IndexOfAny(Path.GetInvalidFileNameChars()));
            Assert.InRange(n.Length, 5, 160);
        }
        Assert.EndsWith(" (2).mp4", b.FileName);
        Assert.Equal(DownloadStatus.Paused, _h.Get(a.Id).Status);
    }

    [Fact]
    public void DefaultName_FallsBackToPageThenVideo()
    {
        Assert.Equal("watch.mp4", DownloadManager.DefaultVideoName(new VideoRequest(new Uri("https://media.test/v/watch"), "  ", [], [], null)));
        Assert.Equal("video.mp4", DownloadManager.DefaultVideoName(new VideoRequest(new Uri("https://media.test/"), null, [], [], null)));
    }

    [Fact]
    public async Task ConcurrencyLimit_QueuesExtra()
    {
        _h.Settings = _h.Settings with { MaxConcurrent = 1 };
        _h.Server.KbpsOverride = 4;
        var a = await _h.Manager.AddVideoAsync(Req(), "one.mp4", VideoDir, null, start: true);
        var b = await _h.Manager.AddVideoAsync(Req(), "two.mp4", VideoDir, null, start: true);
        await _h.Manager.PollOnceAsync();
        Assert.Equal(DownloadStatus.Downloading, _h.Get(a.Id).Status);
        Assert.Equal(DownloadStatus.Queued, _h.Get(b.Id).Status);

        _h.Server.KbpsOverride = null;
        await _h.Manager.PauseAsync(a.Id);
        await _h.Manager.PollOnceAsync();
        Assert.Equal(DownloadStatus.Downloading, _h.Get(b.Id).Status);
        Assert.Equal(DownloadStatus.Finished, (await WaitAsync(b.Id, Ended)).Status);
    }

    [Fact]
    public async Task DirectFileFallback_BecomesAria2Job()
    {
        var file = new SniffedStream(_h.Server.Url("/file/big.bin"), "file", _h.Server.BigFile.Length);
        var r = await _h.Manager.AddVideoAsync(Req("direct", file), "direct.mp4", VideoDir, null, start: true);
        var done = await WaitAsync(r.Id, Ended);
        Assert.Equal(DownloadStatus.Finished, done.Status);
        Assert.Equal(DownloadKind.File, done.Kind);
        Assert.Equal(file.Url.AbsoluteUri, done.Url);
        Assert.Equal(_h.BigHash, Harness.HashOf(done.FullPath));
        var seen = _h.Server.Requests.Where(q => q.Path == "/file/big.bin").ToList();
        Assert.NotEmpty(seen);
        Assert.All(seen, q =>
        {
            Assert.Equal(_h.Server.Url("/blank").AbsoluteUri, q.Referer);
            Assert.Equal("sid=v1", q.Cookie);
            Assert.Equal("GoatTest/1", q.UserAgent);
        });
    }

    [Fact]
    public async Task Restore_RequeuesUnfinishedVideo_KeepsPaused()
    {
        var a = await _h.Manager.AddVideoAsync(Req(), "r1.mp4", VideoDir, null, start: false);
        var b = await _h.Manager.AddVideoAsync(Req(), "r2.mp4", VideoDir, null, start: false);
        _h.Store.Update(_h.Get(b.Id) with { Status = DownloadStatus.Joining }); // as left by a crash mid-join

        _h.Manager = _h.NewManager();
        await _h.Manager.RestoreAsync();
        Assert.Equal(DownloadStatus.Paused, _h.Get(a.Id).Status);
        Assert.Equal(DownloadStatus.Finished, (await WaitAsync(b.Id, Ended)).Status);
    }

    [Fact]
    public async Task AfterStopVideos_NothingNewStarts()
    {
        await _h.Manager.StopVideosAsync();
        var r = await _h.Manager.AddVideoAsync(Req(), "late.mp4", VideoDir, null, start: true);
        await _h.Manager.PollOnceAsync();
        Assert.Equal(DownloadStatus.Queued, _h.Get(r.Id).Status);
    }

    [Fact]
    public async Task Delete_RemovesRecordAndWorkFolder()
    {
        _h.Server.KbpsOverride = 4;
        var r = await _h.Manager.AddVideoAsync(Req(), "gone.mp4", VideoDir, null, start: true);
        await WaitAsync(r.Id, x => x.DoneBytes > 0);
        await _h.Manager.DeleteAsync(r.Id, deleteFiles: true);
        Assert.Null(_h.Store.Get(r.Id));
        Assert.False(Directory.Exists(VideoJobRunner.WorkDir(VideoDir, "gone")));
    }
}
