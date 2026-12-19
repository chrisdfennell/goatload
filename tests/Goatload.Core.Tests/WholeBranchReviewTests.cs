using Goatload.Core.Downloads;
using Goatload.Core.Files;
using Goatload.Core.Store;
using Goatload.Core.Tests.Fakes;

namespace Goatload.Core.Tests;

/// <summary>Findings of the whole-branch review of M5 (see the M5 review notes).</summary>
public sealed class WholeBranchReviewTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("goatload-wb-").FullName;
    private readonly DownloadStore _store;
    private readonly FakeAria2 _aria = new();
    private readonly DownloadManager _mgr;

    private string Dl => Path.Combine(_root, "dl");
    private string Priv => Path.Combine(_root, "private");

    public WholeBranchReviewTests()
    {
        Directory.CreateDirectory(Dl);
        _store = new DownloadStore(Path.Combine(_root, "g.db"));
        _mgr = new DownloadManager(_store, _aria, () => new Settings { DownloadRoot = Dl }, TimeProvider.System,
            torrentsDir: Path.Combine(_root, "torrents"));
    }

    public void Dispose()
    {
        _store.Dispose();
        try { Directory.Delete(_root, true); } catch { }
    }

    private long Insert(string name, DownloadStatus status, long done = 0, bool isPrivate = false, string? dir = null,
        long? total = null, DownloadKind kind = DownloadKind.File, string? url = null) => _store.Insert(new DownloadRecord
        {
            Kind = kind,
            Url = url ?? "https://example.com/" + name,
            FileName = name,
            Dir = dir ?? Dl,
            Category = Category.Other,
            Status = status,
            DoneBytes = done,
            TotalBytes = total,
            IsPrivate = isPrivate,
            CreatedAt = DateTimeOffset.UtcNow,
        });

    private static RequestHeaders NoHeaders => new(null, null, null);

    // Finding 1: "Download privately" never resumes a public row.

    [Fact]
    public async Task ResumeFromCatch_Private_NeverMatchesAPublicRow()
    {
        var id = Insert("a.zip", DownloadStatus.Failed, done: 10);

        var resumed = await _mgr.ResumeFromCatchAsync("https://example.com/a.zip", null, NoHeaders, isPrivate: true);

        Assert.Null(resumed);
        Assert.Empty(_aria.Jobs);
        Assert.Equal(DownloadStatus.Failed, _store.Get(id)!.Status);
    }

    [Fact]
    public async Task ResumeFromCatch_Private_SkipsNewerPublicRow_ResumesOlderPrivateOne()
    {
        Directory.CreateDirectory(Priv);
        var priv = Insert("a.zip", DownloadStatus.Expired, done: 10, isPrivate: true, dir: Priv);
        Insert("a.zip", DownloadStatus.Failed, done: 10);

        var resumed = await _mgr.ResumeFromCatchAsync("https://example.com/a.zip", null, NoHeaders, isPrivate: true);

        Assert.Equal(priv, resumed?.Id);
        Assert.Equal(Priv, Assert.Single(_aria.Jobs).Options["dir"]);
    }

    [Fact]
    public async Task ResumeFromCatch_Public_StillResumesPublicRow()
    {
        var id = Insert("a.zip", DownloadStatus.Failed, done: 10);

        var resumed = await _mgr.ResumeFromCatchAsync("https://example.com/a.zip", null, NoHeaders);

        Assert.Equal(id, resumed?.Id);
    }

    /// <summary>Source guard: the router works out isPrivate before it looks for a row to resume, and passes it on.</summary>
    [Fact]
    public void Router_DecidesPrivateBeforeResuming()
    {
        var router = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Goatload.App", "MessageRouter.cs"));
        var decide = router.IndexOf("var isPrivate = PrivateRules.DefaultPrivate(req", StringComparison.Ordinal);
        var resume = router.IndexOf("ResumeFromCatchAsync(", StringComparison.Ordinal);
        Assert.True(decide >= 0 && resume > decide, "isPrivate must be worked out before ResumeFromCatchAsync");
        Assert.Contains("headers, isPrivate)", router);
    }

    // Finding 4: a restore never deletes a file Goatload didn't (provably) write.

    [Theory]
    [InlineData(DownloadStatus.Queued)]
    [InlineData(DownloadStatus.Paused)]
    public async Task Restore_NothingDownloaded_FileAlreadyThere_KeepsIt_PicksNewName(DownloadStatus status)
    {
        File.WriteAllText(Path.Combine(Dl, "a.zip"), "mine");
        var id = Insert("a.zip", status);

        await _mgr.RestoreAsync();

        Assert.Equal("mine", File.ReadAllText(Path.Combine(Dl, "a.zip")));
        Assert.Equal("a (2).zip", _store.Get(id)!.FileName);
        Assert.Equal("a (2).zip", Assert.Single(_aria.Jobs).Options["out"]);
    }

    [Fact]
    public async Task Restore_ActiveRow_CompleteFileNoControlFile_Finished()
    {
        File.WriteAllBytes(Path.Combine(Dl, "a.zip"), new byte[1000]);
        var id = Insert("a.zip", DownloadStatus.Downloading, done: 900, total: 1000);

        await _mgr.RestoreAsync();

        var r = _store.Get(id)!;
        Assert.Equal(DownloadStatus.Finished, r.Status);
        Assert.Equal(1000, r.DoneBytes);
        Assert.NotNull(r.FinishedAt);
        Assert.Equal(1000, new FileInfo(Path.Combine(Dl, "a.zip")).Length);
        Assert.Empty(_aria.Jobs);
    }

    [Fact]
    public async Task Restore_ActiveRow_WrongSizeNoControlFile_KeepsFile_PicksNewName()
    {
        File.WriteAllText(Path.Combine(Dl, "a.zip"), "short");
        var id = Insert("a.zip", DownloadStatus.Downloading, done: 500, total: 1000);

        await _mgr.RestoreAsync();

        Assert.Equal("short", File.ReadAllText(Path.Combine(Dl, "a.zip")));
        var r = _store.Get(id)!;
        Assert.Equal("a (2).zip", r.FileName);
        Assert.Equal(0, r.DoneBytes);
        Assert.Equal("a (2).zip", Assert.Single(_aria.Jobs).Options["out"]);
    }

    // Finding 5: deleting a row never deletes what a newer row of the same name owns.

    [Fact]
    public async Task Delete_FinishedRow_NameReusedByNewerRow_LeavesItsFiles()
    {
        var old = Insert("a.zip", DownloadStatus.Finished, done: 10, total: 10); // its file was moved away by Chris
        Insert("a.zip", DownloadStatus.Paused, done: 4);
        File.WriteAllText(Path.Combine(Dl, "a.zip"), "newer");
        File.WriteAllText(Path.Combine(Dl, "a.zip.aria2"), "newer control");

        var left = await _mgr.DeleteAsync(old, deleteFiles: true);

        Assert.Empty(left);
        Assert.Null(_store.Get(old));
        Assert.Equal("newer", File.ReadAllText(Path.Combine(Dl, "a.zip")));
        Assert.True(File.Exists(Path.Combine(Dl, "a.zip.aria2")));
    }

    [Fact]
    public async Task Delete_FinishedVideo_NewerVideoOfSameName_KeepsItsPieces()
    {
        var old = Insert("clip.mp4", DownloadStatus.Finished, done: 10, total: 10, kind: DownloadKind.Video);
        Insert("clip.mp4", DownloadStatus.Paused, kind: DownloadKind.Video);
        var work = Video.VideoJobRunner.WorkDir(Dl, "clip");
        Directory.CreateDirectory(work);
        File.WriteAllText(Path.Combine(work, "clip.f137.mp4.part"), "newer pieces");

        await _mgr.DeleteAsync(old, deleteFiles: false);

        Assert.Equal("newer pieces", File.ReadAllText(Path.Combine(work, "clip.f137.mp4.part")));
    }

    [Fact]
    public async Task Delete_UnfinishedVideo_StillDeletesItsWorkFolder()
    {
        var id = Insert("clip.mp4", DownloadStatus.Paused, kind: DownloadKind.Video);
        var work = Video.VideoJobRunner.WorkDir(Dl, "clip");
        Directory.CreateDirectory(work);
        File.WriteAllText(Path.Combine(work, "clip.f137.mp4.part"), "pieces");

        await _mgr.DeleteAsync(id, deleteFiles: false);

        Assert.False(Directory.Exists(work));
    }

    // Finding 6: a job aria2 refuses leaves no row behind (the native host's retries would each add one).

    [Fact]
    public async Task Add_Aria2Refuses_NoRowLeft()
    {
        _aria.RefuseUris = true;

        await Assert.ThrowsAsync<Aria2.Aria2Exception>(() =>
            _mgr.AddAsync(new NewDownload("https://example.com/a.zip", null, null, "a.zip", Dl, Category.Compressed, null), start: true));

        Assert.Empty(_store.ListAll());
    }

    /// <summary>Source guard: a private add that fails is answered as taken, so the browser never keeps its copy.</summary>
    [Fact]
    public void Router_PrivateAddFails_NeverHandedBackToTheBrowser() =>
        Assert.Contains("catch (Exception) when (isPrivate)",
            File.ReadAllText(Path.Combine(RepoRoot(), "src", "Goatload.App", "MessageRouter.cs")));

    // Finding 8: mark private with the private folder's drive gone leaves the row as it was.

    [Fact]
    public async Task MarkPrivate_FolderUnreachable_RowAndJobUntouched()
    {
        var rec = await _mgr.AddAsync(new NewDownload("https://example.com/a.zip", null, null, "a.zip", Dl, Category.Compressed, null), start: true);
        var blocker = Path.Combine(_root, "afile.txt");
        File.WriteAllText(blocker, "in the way"); // a folder under a file can't be made, like an unplugged drive

        await Assert.ThrowsAsync<PrivateFolderMissingException>(() => _mgr.MarkPrivateAsync(rec.Id, Path.Combine(blocker, "Private")));

        Assert.Empty(_aria.Removed);
        var r = _store.Get(rec.Id)!;
        Assert.False(r.IsPrivate);
        Assert.Equal(DownloadStatus.Queued, r.Status);
        Assert.Equal(Dl, r.Dir);
    }

    internal static string RepoRoot()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "Goatload.slnx"))) root = root.Parent;
        return root!.FullName;
    }
}
