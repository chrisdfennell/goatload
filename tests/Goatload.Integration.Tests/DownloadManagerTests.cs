using Goatload.Core.Store;

namespace Goatload.Integration.Tests;

public sealed class DownloadManagerTests
{
    private static long RangeStart(string? range) =>
        range != null && range.StartsWith("bytes=") && long.TryParse(range[6..].Split('-')[0], out var s) ? s : -1;

    [Fact]
    public async Task Segmented_CompletesAndMatches()
    {
        await using var h = await Harness.StartAsync();
        var r = await h.Manager.AddAsync(h.File("/file/big.bin"), start: true);
        var done = await h.WaitFinishedAsync(r.Id);
        Assert.Equal(DownloadStatus.Finished, done.Status);
        Assert.NotNull(done.FinishedAt);
        Assert.Equal(h.BigHash, Harness.HashOf(done.FullPath));
        var ranges = h.Server.Requests.Where(q => q.Path == "/file/big.bin" && q.Range != null).Select(q => q.Range).Distinct().ToList();
        Assert.True(ranges.Count >= 2, $"ranges seen: {string.Join(", ", ranges)}");
    }

    [Fact]
    public async Task Headers_AreForwarded()
    {
        await using var h = await Harness.StartAsync();
        var r = await h.Manager.AddAsync(h.File("/file/h.bin", "h.bin", new RequestHeaders("sid=1", "https://page.test/", "GoatTest/1")), start: true);
        Assert.Equal(DownloadStatus.Finished, (await h.WaitFinishedAsync(r.Id)).Status);
        var seen = h.Server.Requests.Where(q => q.Path == "/file/h.bin").ToList();
        Assert.NotEmpty(seen);
        Assert.All(seen, q =>
        {
            Assert.Equal("sid=1", q.Cookie);
            Assert.Equal("https://page.test/", q.Referer);
            Assert.Equal("GoatTest/1", q.UserAgent);
        });
    }

    [Fact]
    public async Task NoRange_StillCompletes()
    {
        await using var h = await Harness.StartAsync();
        var r = await h.Manager.AddAsync(h.File("/norange/big.bin"), start: true);
        var done = await h.WaitFinishedAsync(r.Id);
        Assert.Equal(DownloadStatus.Finished, done.Status);
        Assert.Equal(h.BigHash, Harness.HashOf(done.FullPath));
    }

    [Fact]
    public async Task TwoQuickAdds_GetDistinctNames()
    {
        await using var h = await Harness.StartAsync();
        var a = h.Manager.AddAsync(h.File("/file/x.bin", "x.bin"), start: false);
        var b = h.Manager.AddAsync(h.File("/file/x.bin", "x.bin"), start: false);
        var names = (await Task.WhenAll(a, b)).Select(r => r.FileName).Order().ToList();
        Assert.Equal(["x (2).bin", "x.bin"], names);
    }

    [Fact]
    public async Task PauseResume_Continues()
    {
        await using var h = await Harness.StartAsync();
        var r = await h.Manager.AddAsync(h.File("/file/big.bin?kbps=500"), start: true);
        await h.WaitAsync(r.Id, x => x.DoneBytes > 0);
        await h.Manager.PauseAsync(r.Id);
        var paused = await h.WaitAsync(r.Id, x => x.Status == DownloadStatus.Paused, 10);
        await Task.Delay(500);
        await h.Manager.PollOnceAsync();
        var before = h.Get(r.Id).DoneBytes;
        await Task.Delay(2000);
        await h.Manager.PollOnceAsync();
        Assert.Equal(DownloadStatus.Paused, h.Get(r.Id).Status);
        Assert.Equal(before, h.Get(r.Id).DoneBytes);
        Assert.True(before < 64 * 1024 * 1024);

        await h.Manager.ResumeAsync(r.Id);
        var done = await h.WaitFinishedAsync(r.Id);
        Assert.Equal(DownloadStatus.Finished, done.Status);
        Assert.Equal(h.BigHash, Harness.HashOf(done.FullPath));
    }

    [Fact]
    public async Task Later_AddsPaused()
    {
        await using var h = await Harness.StartAsync();
        var r = await h.Manager.AddAsync(h.File("/file/later.bin", "later.bin"), start: false);
        await h.Manager.PollOnceAsync();
        Assert.Equal(DownloadStatus.Paused, h.Get(r.Id).Status);
        await Task.Delay(500);
        Assert.DoesNotContain(h.Server.Requests, q => q.Path == "/file/later.bin");
    }

    [Fact]
    public async Task Delete_WithFiles_RemovesFileAndControlFile()
    {
        await using var h = await Harness.StartAsync();
        var r = await h.Manager.AddAsync(h.File("/file/big.bin?kbps=200"), start: true);
        var path = h.Get(r.Id).FullPath;
        await h.WaitAsync(r.Id, _ => File.Exists(path + ".aria2"), 20);
        await h.Manager.DeleteAsync(r.Id, deleteFiles: true);
        Assert.Null(h.Store.Get(r.Id));
        Assert.False(File.Exists(path));
        Assert.False(File.Exists(path + ".aria2"));
    }

    [Fact]
    public async Task MissingFolder_IsCreated()
    {
        await using var h = await Harness.StartAsync();
        var d = h.File("/file/m.bin", "m.bin") with { Dir = Path.Combine(h.Root, "new", "deeper") };
        var r = await h.Manager.AddAsync(d, start: false);
        Assert.True(Directory.Exists(d.Dir));
        Assert.Equal(d.Dir, r.Dir);
    }
}
