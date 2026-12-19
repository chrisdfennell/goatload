using Goatload.Core.Downloads;
using Goatload.Core.Files;
using Goatload.Core.Private;
using Goatload.Core.Store;
using Goatload.Core.Tests.Fakes;
using Goatload.Core.Video;

namespace Goatload.Core.Tests;

/// <summary>A private download whose folder can't be made is held Paused in that folder: never public, never Failed.</summary>
public sealed class PrivateFolderMissingTests : IDisposable
{
    private const string Hash = "0123456789abcdef0123456789abcdef01234567";

    private readonly string _root = Directory.CreateTempSubdirectory("goatload-pf-").FullName;
    private readonly DownloadStore _store;
    private readonly FakeAria2 _aria = new();
    private readonly DownloadManager _mgr;
    private int _told;

    private string Dl => Path.Combine(_root, "dl");
    /// <summary>A folder under an existing file: CreateDirectory throws on any machine, like an unplugged drive.</summary>
    private string Blocker => Path.Combine(_root, "afile.txt");
    private string Unreachable => Path.Combine(Blocker, "Private");

    public PrivateFolderMissingTests()
    {
        File.WriteAllText(Blocker, "in the way");
        _store = new DownloadStore(Path.Combine(_root, "g.db"));
        _mgr = new DownloadManager(_store, _aria, () => new Settings { DownloadRoot = Dl }, TimeProvider.System,
            torrentsDir: Path.Combine(_root, "torrents"));
        _mgr.PrivateFolderMissing += () => _told++;
    }

    public void Dispose()
    {
        _store.Dispose();
        try { Directory.Delete(_root, true); } catch { }
    }

    private Task<DownloadRecord> AddPrivateAsync() =>
        _mgr.AddAsync(new NewDownload("https://example.com/a.zip", null, null, "a.zip", Unreachable, Category.Compressed, null, IsPrivate: true), start: true);

    [Fact]
    public async Task Add_Private_FolderMissing_HeldPausedInPrivateFolder()
    {
        var rec = await AddPrivateAsync();

        var r = _store.Get(rec.Id)!;
        Assert.True(r.IsPrivate);
        Assert.Equal(Unreachable, r.Dir);
        Assert.Equal(DownloadStatus.Paused, r.Status);
        Assert.Empty(_aria.Jobs);
        Assert.Equal(1, _told);
        Assert.DoesNotContain(_mgr.Notes(rec.Id), n => n.Contains("a.zip")); // the details log names nothing
    }

    [Fact]
    public async Task Resume_FolderStillMissing_StaysPaused_ThenResumesOnceBack()
    {
        var rec = await AddPrivateAsync();

        await _mgr.ResumeAsync(rec.Id);

        Assert.Equal(DownloadStatus.Paused, _store.Get(rec.Id)!.Status);
        Assert.Empty(_aria.Jobs);
        Assert.Equal(2, _told);

        File.Delete(Blocker); // the drive is back
        await _mgr.ResumeAsync(rec.Id);

        Assert.Equal(DownloadStatus.Queued, _store.Get(rec.Id)!.Status);
        var job = Assert.Single(_aria.Jobs);
        Assert.Equal(Unreachable, job.Options["dir"]);
        Assert.True(File.GetAttributes(Unreachable).HasFlag(FileAttributes.Hidden)); // made by Goatload: hidden
        Assert.Equal(2, _told);
    }

    [Fact]
    public async Task Restore_PrivateQueuedRows_FolderMissing_PausedAndToldOnce()
    {
        long Insert(string name) => _store.Insert(new DownloadRecord
        {
            Url = "https://example.com/" + name,
            FileName = name,
            Dir = Unreachable,
            Category = Category.Other,
            Status = DownloadStatus.Queued,
            IsPrivate = true,
            CreatedAt = DateTimeOffset.UtcNow,
        });
        var a = Insert("a.bin");
        var b = Insert("b.bin");

        await _mgr.RestoreAsync();

        Assert.Equal(DownloadStatus.Paused, _store.Get(a)!.Status);
        Assert.Equal(DownloadStatus.Paused, _store.Get(b)!.Status);
        Assert.Empty(_aria.Jobs);
        Assert.Equal(1, _told);
    }

    [Fact]
    public async Task Restore_PublicRow_Untouched()
    {
        var id = _store.Insert(new DownloadRecord
        {
            Url = "https://example.com/p.bin",
            FileName = "p.bin",
            Dir = Dl,
            Category = Category.Other,
            Status = DownloadStatus.Queued,
            CreatedAt = DateTimeOffset.UtcNow,
        });

        await _mgr.RestoreAsync();

        Assert.Single(_aria.Jobs);
        Assert.Equal(0, _told);
        Assert.Equal(DownloadStatus.Queued, _store.Get(id)!.Status);
    }

    [Fact]
    public async Task AddVideo_Private_FolderMissing_PausedNotRun()
    {
        var req = new VideoRequest(new Uri("https://example.com/watch"), "clip", [], [], null, IsPrivate: true);

        var rec = await _mgr.AddVideoAsync(req, "clip.mp4", Unreachable, null, start: true, isPrivate: true);

        // No yt-dlp runner here: a started job would have failed with "yt-dlp not found".
        var r = _store.Get(rec.Id)!;
        Assert.Equal(DownloadStatus.Paused, r.Status);
        Assert.True(r.IsPrivate);
        Assert.Equal(Unreachable, r.Dir);
        Assert.Equal(1, _told);
    }

    [Fact]
    public async Task StartTorrent_Private_FolderMissing_PrivatePausedNotSent()
    {
        var (rec, _) = await _mgr.AddTorrentFileAsync(FakeAria2.Torrent(Hash));

        await _mgr.StartTorrentAsync(rec.Id, [1], Unreachable, start: true, isPrivate: true);

        var r = _store.Get(rec.Id)!;
        Assert.True(r.IsPrivate);
        Assert.Equal(DownloadStatus.Paused, r.Status);
        Assert.Equal(Unreachable, r.Dir);
        Assert.Equal("1", r.SelectedFiles);
        Assert.Empty(_aria.Jobs);
        Assert.Equal(1, _told);

        File.Delete(Blocker);
        await _mgr.ResumeAsync(rec.Id);

        var job = Assert.Single(_aria.Jobs);
        Assert.Equal(Unreachable, job.Options["dir"]);
        Assert.Equal("1", job.Options["select-file"]);
    }

    /// <summary>The drive is back with a file of the same name in it: the held one picks a new name, never deletes it.</summary>
    private void DriveBackWith(string name, bool folder = false)
    {
        File.Delete(Blocker);
        Directory.CreateDirectory(Unreachable);
        if (folder) Directory.CreateDirectory(Path.Combine(Unreachable, name));
        else File.WriteAllText(Path.Combine(Unreachable, name), "older");
    }

    [Fact]
    public async Task Resume_HeldNewFile_DriveBackWithSameName_KeepsTheOlderFile()
    {
        var rec = await AddPrivateAsync();
        DriveBackWith("a.zip");

        await _mgr.ResumeAsync(rec.Id);

        Assert.Equal("older", File.ReadAllText(Path.Combine(Unreachable, "a.zip")));
        var r = _store.Get(rec.Id)!;
        Assert.Equal("a (2).zip", r.FileName);
        Assert.Null(r.Error);
        Assert.Equal("a (2).zip", Assert.Single(_aria.Jobs).Options["out"]);
    }

    [Fact]
    public async Task Restore_HeldNewFile_DriveBackWithSameName_KeepsTheOlderFile()
    {
        var rec = await AddPrivateAsync();
        DriveBackWith("a.zip");

        await _mgr.RestoreAsync();

        Assert.Equal("older", File.ReadAllText(Path.Combine(Unreachable, "a.zip")));
        Assert.Equal("a (2).zip", _store.Get(rec.Id)!.FileName);
        Assert.Equal("a (2).zip", Assert.Single(_aria.Jobs).Options["out"]);
    }

    [Fact]
    public async Task Resume_HeldNewFile_StillMissing_StaysNew()
    {
        var rec = await AddPrivateAsync();
        await _mgr.ResumeAsync(rec.Id); // still missing: must remember it never ran
        DriveBackWith("a.zip");

        await _mgr.ResumeAsync(rec.Id);

        Assert.Equal("older", File.ReadAllText(Path.Combine(Unreachable, "a.zip")));
        Assert.Equal("a (2).zip", _store.Get(rec.Id)!.FileName);
    }

    [Fact]
    public async Task Resume_HeldNewVideo_DriveBackWithSameName_PicksNewName()
    {
        var req = new VideoRequest(new Uri("https://example.com/watch"), "clip", [], [], null, IsPrivate: true);
        var rec = await _mgr.AddVideoAsync(req, "clip.mp4", Unreachable, null, start: true, isPrivate: true);
        DriveBackWith("clip.mp4");

        await _mgr.ResumeAsync(rec.Id);

        Assert.Equal("older", File.ReadAllText(Path.Combine(Unreachable, "clip.mp4")));
        Assert.Equal("clip (2).mp4", _store.Get(rec.Id)!.FileName);
    }

    [Fact]
    public async Task Resume_HeldNewTorrent_DriveBackWithSameFolder_GetsJobFolderOfItsOwn()
    {
        var (rec, _) = await _mgr.AddTorrentFileAsync(FakeAria2.Torrent(Hash));
        await _mgr.StartTorrentAsync(rec.Id, [1], Unreachable, start: true, isPrivate: true);
        DriveBackWith("Thing", folder: true);

        await _mgr.ResumeAsync(rec.Id);

        var jobDir = Path.Combine(Unreachable, "Thing (2)");
        Assert.Equal(jobDir, _store.Get(rec.Id)!.Dir);
        Assert.Equal(jobDir, Assert.Single(_aria.Jobs).Options["dir"]);
    }

    [Fact]
    public async Task Delete_HeldNewFile_WithFiles_LeavesTheOlderFile()
    {
        var rec = await AddPrivateAsync();
        DriveBackWith("a.zip");

        var left = await _mgr.DeleteAsync(rec.Id, deleteFiles: true);

        Assert.Empty(left);
        Assert.Null(_store.Get(rec.Id));
        Assert.Equal("older", File.ReadAllText(Path.Combine(Unreachable, "a.zip")));
    }

    [Fact]
    public async Task Delete_HeldNewTorrent_WithFiles_LeavesTheOlderFolder()
    {
        var (rec, _) = await _mgr.AddTorrentFileAsync(FakeAria2.Torrent(Hash));
        await _mgr.StartTorrentAsync(rec.Id, [1], Unreachable, start: true, isPrivate: true);
        DriveBackWith("Thing", folder: true);
        File.WriteAllText(Path.Combine(Unreachable, "Thing", "keep.bin"), "older");

        await _mgr.DeleteAsync(rec.Id, deleteFiles: true);

        Assert.Equal("older", File.ReadAllText(Path.Combine(Unreachable, "Thing", "keep.bin")));
    }

    [Fact]
    public void TargetDir_Private_FolderMissing_IsThatFolder_NoThrow()
    {
        var category = Path.Combine(Dl, "Video");
        Assert.Equal(Unreachable, PrivateRules.TargetDir(true, Unreachable, category));
        Assert.Equal(category, PrivateRules.TargetDir(false, Unreachable, category));
    }

    /// <summary>Source guard: a private catch whose setup Chris declines is dropped, never added as public.</summary>
    [Fact]
    public void Router_NeverFallsBackToPublic()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "Goatload.slnx"))) root = root.Parent;
        Assert.NotNull(root);
        var router = File.ReadAllText(Path.Combine(root.FullName, "src", "Goatload.App", "MessageRouter.cs"));
        Assert.DoesNotContain("isPrivate && app.EnsurePrivateSetup", router);
        Assert.DoesNotContain("add(app.EnsurePrivateSetup", router);
    }
}
