using Goatload.Core.Store;

namespace Goatload.Integration.Tests;

public sealed class MarkPrivateTests
{
    private static long RangeStart(string? range) =>
        range != null && range.StartsWith("bytes=") && long.TryParse(range[6..].Split('-')[0], out var s) ? s : -1;

    [Fact]
    public async Task MarkPrivate_PausedPartial_MovesWithControlFile_AndResumes()
    {
        await using var h = await Harness.StartAsync();
        var r = await h.Manager.AddAsync(h.File("/file/big.bin?kbps=150"), start: true);
        var path = h.Get(r.Id).FullPath;
        await h.WaitAsync(r.Id, x => File.Exists(path + ".aria2") && x.DoneBytes > 8 * 1024 * 1024);
        await Task.Delay(5500); // aria2 saves its control file every 5 s
        await h.Manager.PauseAsync(r.Id);
        var paused = await h.WaitAsync(r.Id, x => x.Status == DownloadStatus.Paused, 10);
        Assert.True(paused.DoneBytes < h.Server.BigFile.Length, $"not partial: {paused.DoneBytes}");

        // The name is taken in the private folder, so the file and its control file both take the next free one.
        var priv = Path.Combine(h.Root, "private");
        Directory.CreateDirectory(priv);
        File.WriteAllText(Path.Combine(priv, "big.bin"), "someone else's");
        await h.Manager.MarkPrivateAsync(r.Id, priv);

        var m = h.Get(r.Id);
        Assert.True(m.IsPrivate);
        Assert.Equal(DownloadStatus.Paused, m.Status);
        Assert.Equal(Path.Combine(priv, "big (2).bin"), m.FullPath);
        Assert.True(File.Exists(m.FullPath) && File.Exists(m.FullPath + ".aria2"), "file or control file not moved");
        Assert.False(File.Exists(path) || File.Exists(path + ".aria2"), "left behind in the old folder");
        Assert.Equal("someone else's", File.ReadAllText(Path.Combine(priv, "big.bin")));

        h.Server.KbpsOverride = 0;
        var seenBefore = h.Server.Requests.Count;
        await h.Manager.ResumeAsync(r.Id);
        var done = await h.WaitFinishedAsync(r.Id);
        Assert.Equal(DownloadStatus.Finished, done.Status);
        Assert.Empty(h.Manager.Notes(r.Id)); // continued from the control file, not restarted
        Assert.Equal(h.BigHash, Harness.HashOf(done.FullPath));
        Assert.Contains(h.Server.Requests.Skip(seenBefore), q => RangeStart(q.Range) > 0);
    }

    [Fact]
    public async Task MarkPrivate_WhileDownloading_Throws()
    {
        await using var h = await Harness.StartAsync();
        var r = await h.Manager.AddAsync(h.File("/file/big.bin?kbps=150"), start: true);
        await h.WaitAsync(r.Id, x => x is { Status: DownloadStatus.Downloading, DoneBytes: > 0 });
        var priv = Path.Combine(h.Root, "private");

        await Assert.ThrowsAsync<InvalidOperationException>(() => h.Manager.MarkPrivateAsync(r.Id, priv));
        var after = h.Get(r.Id);
        Assert.False(after.IsPrivate);
        Assert.Equal(h.DownloadDir, after.Dir);
        Assert.False(Directory.Exists(priv) && Directory.EnumerateFileSystemEntries(priv).Any());
        await h.Manager.DeleteAsync(r.Id, deleteFiles: true);
    }
}
