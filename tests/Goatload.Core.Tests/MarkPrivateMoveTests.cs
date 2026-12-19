using Goatload.Core.Downloads;
using Goatload.Core.Files;
using Goatload.Core.Store;
using Goatload.Core.Tests.Fakes;
using Goatload.Core.Video;

namespace Goatload.Core.Tests;

public sealed class MarkPrivateMoveTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("goatload-mp-").FullName;
    private readonly DownloadStore _store;
    private readonly FakeAria2 _aria = new();
    private readonly DownloadManager _mgr;

    private string Dl => Path.Combine(_root, "dl");
    private string Priv => Path.Combine(_root, "private");

    public MarkPrivateMoveTests()
    {
        Directory.CreateDirectory(Dl);
        Directory.CreateDirectory(Priv);
        _store = new DownloadStore(Path.Combine(_root, "g.db"));
        _mgr = new DownloadManager(_store, _aria, () => new Settings { DownloadRoot = Dl }, TimeProvider.System,
            torrentsDir: Path.Combine(_root, "torrents"));
    }

    public void Dispose()
    {
        _store.Dispose();
        try { Directory.Delete(_root, true); } catch { }
    }

    private long Insert(DownloadKind kind, string name, DownloadStatus status, string? selected = null) => _store.Insert(new DownloadRecord
    {
        Kind = kind,
        Url = "https://example.com/" + name,
        FileName = name,
        Dir = Dl,
        Category = Category.Other,
        Status = status,
        SelectedFiles = selected,
        CreatedAt = DateTimeOffset.UtcNow,
    });

    [Fact]
    public async Task PausedVideo_WorkFolderMovesToNewStem()
    {
        var id = Insert(DownloadKind.Video, "clip.mp4", DownloadStatus.Paused);
        var oldWork = VideoJobRunner.WorkDir(Dl, "clip");
        Directory.CreateDirectory(oldWork);
        File.WriteAllText(Path.Combine(oldWork, "clip.f137.mp4.part"), "partial");
        File.WriteAllText(Path.Combine(Priv, "clip.mp4"), "someone else's");

        await _mgr.MarkPrivateAsync(id, Priv);

        var r = _store.Get(id)!;
        Assert.True(r.IsPrivate);
        Assert.Equal(Priv, r.Dir);
        Assert.Equal("clip (2).mp4", r.FileName);
        Assert.Equal(DownloadStatus.Paused, r.Status);
        Assert.Equal("partial", File.ReadAllText(Path.Combine(VideoJobRunner.WorkDir(Priv, "clip (2)"), "clip.f137.mp4.part")));
        Assert.False(Directory.Exists(oldWork));
        Assert.Equal("someone else's", File.ReadAllText(Path.Combine(Priv, "clip.mp4")));
    }

    [Fact]
    public async Task FinishedTorrent_TakenName_GetsJobFolderOfItsOwn()
    {
        var id = Insert(DownloadKind.Torrent, "Thing", DownloadStatus.Finished, selected: "1,2");
        Directory.CreateDirectory(Path.Combine(Dl, "Thing"));
        File.WriteAllText(Path.Combine(Dl, "Thing", "a.bin"), "a");
        Directory.CreateDirectory(Path.Combine(Priv, "Thing"));

        await _mgr.MarkPrivateAsync(id, Priv);

        var r = _store.Get(id)!;
        Assert.True(r.IsPrivate);
        Assert.Equal(Path.Combine(Priv, "Thing (2)"), r.Dir);
        Assert.Equal("a", File.ReadAllText(Path.Combine(r.FullPath, "a.bin")));
        Assert.False(Directory.Exists(Path.Combine(Dl, "Thing")));
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(Priv, "Thing")));
    }

    [Fact]
    public async Task FailedMove_PutsEverythingBack_RecordStays()
    {
        var id = Insert(DownloadKind.File, "big.bin", DownloadStatus.Paused);
        var file = Path.Combine(Dl, "big.bin");
        File.WriteAllText(file, "data");
        File.WriteAllText(file + ".aria2", "ctl");

        // The file moves first; the control file is held open, so its move fails and the file must come back.
        using (new FileStream(file + ".aria2", FileMode.Open, FileAccess.Read, FileShare.None))
            await Assert.ThrowsAsync<IOException>(() => _mgr.MarkPrivateAsync(id, Priv));

        var r = _store.Get(id)!;
        Assert.False(r.IsPrivate);
        Assert.Equal(Dl, r.Dir);
        Assert.Equal("big.bin", r.FileName);
        Assert.Equal("data", File.ReadAllText(file));
        Assert.Equal("ctl", File.ReadAllText(file + ".aria2"));
        Assert.Empty(Directory.EnumerateFileSystemEntries(Priv));
    }
}
