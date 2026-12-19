using Goatload.Core.Files;
using Goatload.Core.Store;

namespace Goatload.Integration.Tests;

public sealed class RestartTests
{
    private static long RangeStart(string? range) =>
        range != null && range.StartsWith("bytes=") && long.TryParse(range[6..].Split('-')[0], out var s) ? s : -1;

    /// <summary>Downloads slowly until aria2 has saved real progress, and proves the job is mid-flight.</summary>
    private static async Task WaitMidFlightAsync(Harness h, long id, string path)
    {
        await h.WaitAsync(id, x => File.Exists(path + ".aria2") && x.DoneBytes > 8 * 1024 * 1024);
        await Task.Delay(5500); // aria2 saves its control file every 5 s
        await h.Manager.PollOnceAsync();
        var r = h.Get(id);
        Assert.True(File.Exists(path + ".aria2"), "control file missing before the kill");
        Assert.True(r.Status == DownloadStatus.Downloading && r.DoneBytes < h.Server.BigFile.Length, $"not mid-flight: {r.Status} {r.DoneBytes}");
    }

    private static async Task RestartAria2Async(Harness h, bool crash)
    {
        if (crash) h.Aria.Kill();
        await h.Aria.DisposeAsync();
        h.Aria = await Aria2Fixture.StartAsync();
        h.Manager = h.NewManager();
        await h.Manager.RestoreAsync();
    }

    [Fact]
    public async Task KillAria2_ThenRestore_ResumesFromPartial()
    {
        await using var h = await Harness.StartAsync();
        var r = await h.Manager.AddAsync(h.File("/file/big.bin?kbps=150"), start: true);
        var path = h.Get(r.Id).FullPath;
        await WaitMidFlightAsync(h, r.Id, path);

        await RestartAria2Async(h, crash: true);
        Assert.Empty(h.Manager.Notes(r.Id)); // continued from the control file, not restarted
        h.Server.KbpsOverride = 0;
        var seenBefore = h.Server.Requests.Count;

        var done = await h.WaitFinishedAsync(r.Id);
        Assert.Equal(DownloadStatus.Finished, done.Status);
        Assert.Equal(h.BigHash, Harness.HashOf(path));
        Assert.Contains(h.Server.Requests.Skip(seenBefore), q => RangeStart(q.Range) > 0);
    }

    [Fact]
    public async Task FileWithoutControlFile_KeptAndRestartedUnderNewName()
    {
        await using var h = await Harness.StartAsync();
        Directory.CreateDirectory(h.DownloadDir);
        var path = Path.Combine(h.DownloadDir, "big.bin");
        var garbage = new byte[1024 * 1024];
        new Random(7).NextBytes(garbage);
        File.WriteAllBytes(path, garbage);
        var id = h.Store.Insert(new DownloadRecord
        {
            Url = h.Server.Url("/file/big.bin").ToString(), FileName = "big.bin", Dir = h.DownloadDir,
            Category = Category.Other, Status = DownloadStatus.Downloading, DoneBytes = garbage.Length, CreatedAt = DateTimeOffset.UtcNow,
        });

        await h.Manager.RestoreAsync();
        var done = await h.WaitFinishedAsync(id);
        Assert.Equal(DownloadStatus.Finished, done.Status);
        Assert.Null(done.Error);
        Assert.Equal(garbage, File.ReadAllBytes(path)); // never deleted: it may not be Goatload's
        Assert.Equal("big (2).bin", done.FileName);
        Assert.Equal(h.BigHash, Harness.HashOf(done.FullPath));
    }

    [Fact]
    public async Task ExpiredCookie_ShowsExpired_ThenRecatchResumes()
    {
        await using var h = await Harness.StartAsync();
        h.Server.RequiredCookie = "session=old";
        var url = h.Server.Url("/file/big.bin?kbps=150").ToString();
        var r = await h.Manager.AddAsync(h.File("/file/big.bin?kbps=150", headers: new RequestHeaders("session=old", null, null)), start: true);
        var path = h.Get(r.Id).FullPath;
        await WaitMidFlightAsync(h, r.Id, path);

        h.Server.RequiredCookie = "session=new";
        await RestartAria2Async(h, crash: true);
        var expired = await h.WaitAsync(r.Id, x => x.Status is DownloadStatus.Expired or DownloadStatus.Failed or DownloadStatus.Finished);
        Assert.True(expired.Status == DownloadStatus.Expired, $"{expired.Status} {expired.DoneBytes}/{expired.TotalBytes} {expired.Error} notes={string.Join(",", h.Manager.Notes(r.Id))} ctl={File.Exists(path + ".aria2")}");
        Assert.Equal("Link expired, click the link again", expired.Error);

        h.Server.KbpsOverride = 0;
        Assert.Empty(h.Manager.Notes(r.Id));
        var seenBefore = h.Server.Requests.Count;
        var resumed = await h.Manager.ResumeFromCatchAsync(url, null, new RequestHeaders("session=new", null, null));
        Assert.NotNull(resumed);
        Assert.Equal(r.Id, resumed!.Id);
        var done = await h.WaitFinishedAsync(r.Id);
        Assert.Equal(DownloadStatus.Finished, done.Status);
        Assert.Equal(h.BigHash, Harness.HashOf(path));
        Assert.Contains(h.Server.Requests.Skip(seenBefore), q => RangeStart(q.Range) > 0);
    }

    [Fact]
    public async Task ResumeFromCatch_NoMatch_ReturnsNull()
    {
        await using var h = await Harness.StartAsync();
        Assert.Null(await h.Manager.ResumeFromCatchAsync("https://x.test/none", null, new RequestHeaders(null, null, null)));
    }

    [Fact]
    public async Task PausedStaysPaused_AfterRestore()
    {
        await using var h = await Harness.StartAsync();
        var r = await h.Manager.AddAsync(h.File("/file/big.bin?kbps=500"), start: true);
        await h.WaitAsync(r.Id, x => x.DoneBytes > 0);
        await h.Manager.PauseAsync(r.Id);
        await h.WaitAsync(r.Id, x => x.Status == DownloadStatus.Paused, 10);

        await RestartAria2Async(h, crash: false);
        var seenBefore = h.Server.Requests.Count;
        for (var i = 0; i < 5; i++) { await h.Manager.PollOnceAsync(); await Task.Delay(300); }
        Assert.Equal(DownloadStatus.Paused, h.Get(r.Id).Status);
        Assert.Equal(seenBefore, h.Server.Requests.Count);

        await h.Manager.ResumeAsync(r.Id);
        var done = await h.WaitFinishedAsync(r.Id);
        Assert.Equal(DownloadStatus.Finished, done.Status);
        Assert.Equal(h.BigHash, Harness.HashOf(done.FullPath));
    }
}
