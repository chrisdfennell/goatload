using Goatload.Core.Aria2;
using Goatload.Core.Downloads;
using Goatload.Core.Files;
using Goatload.Core.Store;
using Goatload.Core.Tests.Fakes;

namespace Goatload.Core.Tests;

public sealed class TorrentFlowTests : IDisposable
{
    private const string Hash = "0123456789abcdef0123456789abcdef01234567";
    private const string Base32 = "AERUKZ4JVPG66AJDIVTYTK6N54ASGRLH"; // the same hash, base32

    private readonly string _root = Directory.CreateTempSubdirectory("goatload-tf-").FullName;
    private readonly DownloadStore _store;
    private readonly FakeAria2 _aria = new();
    private readonly DownloadManager _mgr;
    private readonly List<(long Id, IReadOnlyList<Aria2File> Files)> _picks = [];
    private Settings _settings;

    private string TorrentsDir => Path.Combine(_root, "torrents");

    public TorrentFlowTests()
    {
        _settings = new Settings { DownloadRoot = Path.Combine(_root, "dl") };
        _store = new DownloadStore(Path.Combine(_root, "g.db"));
        _mgr = new DownloadManager(_store, _aria, () => _settings, TimeProvider.System, torrentsDir: TorrentsDir);
        _mgr.FilesNeeded += (id, files) => _picks.Add((id, files));
    }

    public void Dispose()
    {
        _store.Dispose();
        try { Directory.Delete(_root, true); } catch { }
    }

    [Fact]
    public async Task Magnet_GoesGettingInfo_ThenPickingFiles()
    {
        var (rec, again) = await _mgr.AddMagnetAsync($"magnet:?xt=urn:btih:{Hash.ToUpperInvariant()}&dn=Some+Thing");
        Assert.False(again);
        Assert.Equal(DownloadStatus.GettingInfo, _store.Get(rec.Id)!.Status);
        Assert.Equal("Some Thing", rec.FileName);
        Assert.Equal(Hash, rec.InfoHash);
        var meta = Assert.Single(_aria.Jobs);
        Assert.Equal("true", meta.Options["bt-metadata-only"]);
        Assert.Equal("true", meta.Options["bt-save-metadata"]);
        Assert.Equal(TorrentsDir, meta.Options["dir"]);
        Assert.Empty(_picks);

        _aria.CompleteMetadata(meta.Gid, Hash);
        await _mgr.PollOnceAsync();
        await _mgr.PollOnceAsync();

        var r = _store.Get(rec.Id)!;
        Assert.Equal(DownloadStatus.PickingFiles, r.Status);
        Assert.Equal(Hash, r.InfoHash);
        Assert.Equal(Path.Combine(TorrentsDir, Hash + ".torrent"), r.TorrentFile);
        Assert.Equal("Thing", r.FileName);
        var job = Assert.Single(_aria.Jobs);
        Assert.Equal("paused", job.Status);
        Assert.Equal(Hash, job.InfoHash);
        var pick = Assert.Single(_picks);
        Assert.Equal(rec.Id, pick.Id);
        Assert.Equal(2, pick.Files.Count);
    }

    [Fact]
    public async Task Magnet_PausedThenResumed_StillReachesPicker()
    {
        var (rec, _) = await _mgr.AddMagnetAsync($"magnet:?xt=urn:btih:{Hash}");
        await _mgr.PauseAsync(rec.Id);
        await _mgr.ResumeAsync(rec.Id);
        Assert.Equal(DownloadStatus.GettingInfo, _store.Get(rec.Id)!.Status);
        await _mgr.PollOnceAsync();

        _aria.CompleteMetadata(_aria.Jobs.Single().Gid, Hash);
        await _mgr.PollOnceAsync();

        var r = _store.Get(rec.Id)!;
        Assert.Equal(DownloadStatus.PickingFiles, r.Status);
        Assert.NotNull(r.TorrentFile);
        Assert.Single(_picks);
    }

    [Fact]
    public async Task SameInfoHash_AlreadyThere()
    {
        var first = await _mgr.AddTorrentFileAsync(FakeAria2.Torrent(Hash));
        Assert.False(first.AlreadyThere);
        Assert.Equal(DownloadStatus.PickingFiles, first.Record.Status);
        Assert.True(File.Exists(Path.Combine(TorrentsDir, Hash + ".torrent")));

        var second = await _mgr.AddTorrentFileAsync(FakeAria2.Torrent(Hash));
        var magnet = await _mgr.AddMagnetAsync($"magnet:?xt=urn:btih:{Hash}");

        Assert.True(second.AlreadyThere);
        Assert.True(magnet.AlreadyThere);
        Assert.Equal(first.Record.Id, second.Record.Id);
        Assert.Equal(first.Record.Id, magnet.Record.Id);
        Assert.Single(_store.ListAll());
        Assert.Single(_aria.Jobs, j => j.Status != "removed");
        Assert.Single(_picks);
    }

    [Fact]
    public async Task SameInfoHash_AriaRefusesHeldHash_AlreadyThere()
    {
        _aria.RefuseHeldHashes = true;
        var first = await _mgr.AddTorrentFileAsync(FakeAria2.Torrent(Hash));

        var second = await _mgr.AddTorrentFileAsync(FakeAria2.Torrent(Hash));

        Assert.True(second.AlreadyThere);
        Assert.Equal(first.Record.Id, second.Record.Id);
        Assert.Single(_store.ListAll());
        Assert.Single(_aria.Jobs);
    }

    [Fact]
    public async Task MagnetClickedTwice_OneJob_ExistingRowShown()
    {
        var first = await _mgr.AddMagnetAsync($"magnet:?xt=urn:btih:{Hash}");
        var second = await _mgr.AddMagnetAsync($"magnet:?dn=x&xt=urn:btih:{Base32}");
        var file = await _mgr.AddTorrentFileAsync(FakeAria2.Torrent(Hash));

        Assert.True(second.AlreadyThere);
        Assert.True(file.AlreadyThere);
        Assert.Equal(first.Record.Id, second.Record.Id);
        Assert.Equal(first.Record.Id, file.Record.Id);
        Assert.Single(_store.ListAll());
        Assert.Single(_aria.Jobs);
    }

    [Theory]
    [InlineData("hello")]
    [InlineData("")]
    [InlineData("<html>d</html>")]
    public async Task NotATorrent_Rejected(string text)
    {
        var e = await Assert.ThrowsAsync<NotATorrentException>(() => _mgr.AddTorrentFileAsync(System.Text.Encoding.ASCII.GetBytes(text)));
        Assert.Equal("Not a torrent file", e.Message);
        Assert.Empty(_store.ListAll());
        Assert.Empty(_aria.Jobs);
    }

    [Fact]
    public async Task Malformed_AriaRefuses_Rejected()
    {
        var e = await Assert.ThrowsAsync<NotATorrentException>(() => _mgr.AddTorrentFileAsync("d3:foo3:bare"u8.ToArray()));
        Assert.Equal("Not a torrent file", e.Message);
        Assert.Empty(_store.ListAll());
    }

    [Fact]
    public async Task Oversize_Rejected()
    {
        var big = new byte[16 * 1024 * 1024 + 1];
        FakeAria2.Torrent(Hash).CopyTo(big, 0);
        var e = await Assert.ThrowsAsync<NotATorrentException>(() => _mgr.AddTorrentFileAsync(big));
        Assert.Equal("Not a torrent file", e.Message);
        Assert.Empty(_store.ListAll());
        Assert.Empty(_aria.Jobs);
    }

    [Fact]
    public async Task NotAMagnet_Rejected()
    {
        await Assert.ThrowsAsync<NotATorrentException>(() => _mgr.AddMagnetAsync("magnet:?dn=nothing"));
        Assert.Empty(_store.ListAll());
        Assert.Empty(_aria.Jobs);
    }

    [Fact]
    public async Task StartTorrent_SetsDirFilesAndSeedRatio_ThenUnpauses()
    {
        var (rec, _) = await _mgr.AddTorrentFileAsync(FakeAria2.Torrent(Hash));
        var dir = Path.Combine(_root, "pick");

        await _mgr.StartTorrentAsync(rec.Id, [2], dir, start: true);

        // aria2 won't move a torrent's files with changeOption: the paused job is replaced by one in the right dir.
        var job = Assert.Single(_aria.Jobs);
        var o = job.Options;
        Assert.Equal(dir, o["dir"]);
        Assert.Equal("2", o["select-file"]);
        Assert.Equal("1", o["seed-ratio"]);
        Assert.Equal("false", o["pause"]);
        Assert.Equal("active", job.Status);
        var r = _store.Get(rec.Id)!;
        Assert.Equal(DownloadStatus.Queued, r.Status);
        Assert.Equal(dir, r.Dir);
        Assert.Equal("2", r.SelectedFiles);
        Assert.Equal(200, r.TotalBytes);
    }

    [Fact]
    public async Task StartTorrent_Private_MarksRowPrivate()
    {
        var (pub, _) = await _mgr.AddTorrentFileAsync(FakeAria2.Torrent(Hash));
        await _mgr.StartTorrentAsync(pub.Id, [1], Path.Combine(_root, "vault"), start: false, isPrivate: true);
        Assert.True(_store.Get(pub.Id)!.IsPrivate);
    }

    [Fact]
    public async Task StartTorrent_StopWhenFinished_SeedTimeZero()
    {
        _settings = _settings with { SeedRatio = null };
        var (rec, _) = await _mgr.AddTorrentFileAsync(FakeAria2.Torrent(Hash));

        await _mgr.StartTorrentAsync(rec.Id, [1, 2], Path.Combine(_root, "pick"), start: false);

        var o = Assert.Single(_aria.Jobs).Options;
        Assert.Equal("0", o["seed-time"]);
        Assert.False(o.ContainsKey("seed-ratio"));
        Assert.Equal("1,2", o["select-file"]);
        Assert.Equal("paused", _aria.Jobs.Single().Status);
        Assert.Equal(DownloadStatus.Paused, _store.Get(rec.Id)!.Status);
    }

    [Fact]
    public async Task CancelTorrent_RemovesJobRecordAndTorrentFile()
    {
        var (rec, _) = await _mgr.AddTorrentFileAsync(FakeAria2.Torrent(Hash));

        await _mgr.CancelTorrentAsync(rec.Id);

        Assert.Empty(_store.ListAll());
        Assert.Empty(_aria.Jobs);
        Assert.False(File.Exists(Path.Combine(TorrentsDir, Hash + ".torrent")));
    }

    [Fact]
    public async Task DeleteWithFiles_NotStarted_LeavesSameNamedFolder()
    {
        var (rec, _) = await _mgr.AddTorrentFileAsync(FakeAria2.Torrent(Hash));
        var other = Path.Combine(rec.FullPath, "someone-elses.txt");
        Directory.CreateDirectory(rec.FullPath);
        File.WriteAllText(other, "keep");

        await _mgr.DeleteAsync(rec.Id, deleteFiles: true);

        Assert.True(File.Exists(other));
        Assert.Empty(_store.ListAll());
        Assert.False(File.Exists(rec.TorrentFile));
    }

    [Fact]
    public async Task DeleteWithFiles_FileRecord_NeverDeletesAFolder()
    {
        var dir = Path.Combine(_root, "dl");
        var other = Path.Combine(dir, "big.bin", "inside.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(other)!);
        File.WriteAllText(other, "keep");
        var id = _store.Insert(new DownloadRecord
        {
            Url = "https://x.test/big.bin", FileName = "big.bin", Dir = dir, Category = Category.Other,
            Status = DownloadStatus.Finished, CreatedAt = DateTimeOffset.UnixEpoch,
        });

        await _mgr.DeleteAsync(id, deleteFiles: true);

        Assert.True(File.Exists(other));
        Assert.Empty(_store.ListAll());
    }

    [Fact]
    public async Task TorrentName_IsAriasOwnFolder_DeleteRemovesOnlyThat()
    {
        // aria2 percent-encodes what Windows forbids: "Show: S01?" is written as "Show%3A S01%3F".
        _aria.TorrentName = "Show: S01?";
        var (rec, _) = await _mgr.AddTorrentFileAsync(FakeAria2.Torrent(Hash));
        Assert.Equal("Show%3A S01%3F", rec.FileName);
        var dir = Path.Combine(_root, "pick");
        await _mgr.StartTorrentAsync(rec.Id, [1, 2], dir, start: true);
        var r = _store.Get(rec.Id)!;
        var ariaFolder = Path.Combine(dir, "Show%3A S01%3F");
        Assert.Equal(ariaFolder, r.FullPath);
        Directory.CreateDirectory(ariaFolder);
        File.WriteAllText(Path.Combine(ariaFolder, "a.bin"), "x");
        var other = Path.Combine(dir, "Show_ S01_", "keep.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(other)!);
        File.WriteAllText(other, "keep");

        await _mgr.DeleteAsync(rec.Id, deleteFiles: true);

        Assert.False(Directory.Exists(ariaFolder));
        Assert.True(File.Exists(other));
        Assert.Empty(_store.ListAll());
    }

    [Fact]
    public async Task TorrentName_ExistingAriaFolder_GoesToSuffixedFolder()
    {
        _aria.TorrentName = "Show: S01?";
        var dir = Path.Combine(_root, "pick");
        Directory.CreateDirectory(Path.Combine(dir, "Show%3A S01%3F"));
        var (rec, _) = await _mgr.AddTorrentFileAsync(FakeAria2.Torrent(Hash));

        await _mgr.StartTorrentAsync(rec.Id, [1], dir, start: true);

        Assert.Equal(Path.Combine(dir, "Show%3A S01%3F (2)", "Show%3A S01%3F"), _store.Get(rec.Id)!.FullPath);
    }

    [Fact]
    public async Task SameName_StartedBeforeFoldersExist_NeverShareASuffixedFolder()
    {
        var dir = Path.Combine(_root, "pick");
        Directory.CreateDirectory(Path.Combine(dir, "Thing")); // someone else's folder
        var a = await _mgr.AddTorrentFileAsync(FakeAria2.Torrent(new string('a', 40)));
        var b = await _mgr.AddTorrentFileAsync(FakeAria2.Torrent(new string('b', 40)));

        await _mgr.StartTorrentAsync(a.Record.Id, [1], dir, start: true);
        await _mgr.StartTorrentAsync(b.Record.Id, [1], dir, start: true);

        Assert.Equal(Path.Combine(dir, "Thing (2)", "Thing"), _store.Get(a.Record.Id)!.FullPath);
        Assert.Equal(Path.Combine(dir, "Thing (3)", "Thing"), _store.Get(b.Record.Id)!.FullPath);
    }

    [Fact]
    public async Task GettingInfo_GetsItsOwnSlot()
    {
        await _mgr.AddMagnetAsync($"magnet:?xt=urn:btih:{Hash}");
        await _mgr.PollOnceAsync();
        Assert.Equal("4", _aria.Global["max-concurrent-downloads"]);

        _aria.CompleteMetadata(_aria.Jobs.Single().Gid, Hash);
        await _mgr.PollOnceAsync();
        Assert.Equal("3", _aria.Global["max-concurrent-downloads"]);
    }

    [Fact]
    public async Task DeleteWithFiles_FileInUse_RecordAndTorrentGone_LeftoverReported()
    {
        var (rec, _) = await _mgr.AddTorrentFileAsync(FakeAria2.Torrent(Hash));
        await _mgr.StartTorrentAsync(rec.Id, [1, 2], Path.Combine(_root, "pick"), start: true);
        var r = _store.Get(rec.Id)!;
        Directory.CreateDirectory(r.FullPath);

        IReadOnlyList<string> left;
        using (File.Create(Path.Combine(r.FullPath, "a.bin"))) // held open, as a player would
            left = await _mgr.DeleteAsync(r.Id, deleteFiles: true);

        Assert.Equal([r.FullPath], left);
        Assert.Empty(_store.ListAll());
        Assert.False(File.Exists(r.TorrentFile));
    }

    [Fact]
    public async Task Resume_TorrentFileGone_MarkedFailed()
    {
        var id = InsertTorrent(DownloadStatus.Failed, total: 100, uploaded: 0);
        File.Delete(Path.Combine(TorrentsDir, Hash + ".torrent"));

        await _mgr.ResumeAsync(id);

        var r = _store.Get(id)!;
        Assert.Equal(DownloadStatus.Failed, r.Status);
        Assert.Contains(".torrent", r.Error);
        Assert.Empty(_aria.Jobs);
    }

    [Fact]
    public async Task DeleteWithFiles_JobFolderNeverCreated_NothingLeft()
    {
        var dir = Path.Combine(_root, "pick");
        Directory.CreateDirectory(Path.Combine(dir, "Thing"));
        var (rec, _) = await _mgr.AddTorrentFileAsync(FakeAria2.Torrent(Hash));
        await _mgr.StartTorrentAsync(rec.Id, [1], dir, start: true); // into "Thing (2)", which aria2 never made

        var clock = System.Diagnostics.Stopwatch.StartNew();
        var left = await _mgr.DeleteAsync(rec.Id, deleteFiles: true);

        Assert.Empty(left);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(2), clock.Elapsed.ToString());
        Assert.Empty(_store.ListAll());
    }

    [Fact]
    public async Task Resume_FailedBeforeFilesPicked_BackToPicker()
    {
        var id = InsertTorrent(DownloadStatus.Failed, total: 300, uploaded: 0);
        _store.Update(_store.Get(id)! with { SelectedFiles = null, DoneBytes = 0 });

        await _mgr.ResumeAsync(id);

        var r = _store.Get(id)!;
        Assert.Equal(DownloadStatus.PickingFiles, r.Status);
        Assert.Null(r.Error);
        var job = Assert.Single(_aria.Jobs);
        Assert.Equal("paused", job.Status);
        Assert.False(job.Options.ContainsKey("select-file"));
        Assert.Equal(id, Assert.Single(_picks).Id);
    }

    private long InsertTorrent(DownloadStatus status, long total, long uploaded)
    {
        Directory.CreateDirectory(TorrentsDir);
        var file = Path.Combine(TorrentsDir, Hash + ".torrent");
        File.WriteAllBytes(file, FakeAria2.Torrent(Hash));
        return _store.Insert(new DownloadRecord
        {
            Kind = DownloadKind.Torrent,
            Url = "magnet:?xt=urn:btih:" + Hash,
            FileName = "Thing",
            Dir = Path.Combine(_root, "dl"),
            Category = Category.Torrents,
            Status = status,
            InfoHash = Hash,
            TorrentFile = file,
            SelectedFiles = "1,2",
            TotalBytes = total,
            DoneBytes = total,
            UploadedBytes = uploaded,
            CreatedAt = DateTimeOffset.UnixEpoch,
        });
    }

    [Fact]
    public async Task Restore_FullyPaidSeeding_MarkedFinished_NotReadded()
    {
        var id = InsertTorrent(DownloadStatus.Seeding, total: 100, uploaded: 100);

        await _mgr.RestoreAsync();

        Assert.Empty(_aria.Jobs);
        var r = _store.Get(id)!;
        Assert.Equal(DownloadStatus.Finished, r.Status);
        Assert.NotNull(r.FinishedAt);
    }

    [Fact]
    public async Task Restore_Seeding_UsesOwedRatio_AndSeedUnverified()
    {
        var id = InsertTorrent(DownloadStatus.Seeding, total: 100, uploaded: 40);

        await _mgr.RestoreAsync();

        var job = Assert.Single(_aria.Jobs);
        Assert.Equal("0.6", job.Options["seed-ratio"]);
        Assert.Equal("true", job.Options["bt-seed-unverified"]);
        Assert.Equal("1,2", job.Options["select-file"]);
        Assert.Equal(Path.Combine(_root, "dl"), job.Options["dir"]);
        Assert.Equal("false", job.Options["pause"]);

        job.Seeder = true;
        job.Upload = 10;
        await _mgr.PollOnceAsync();
        var r = _store.Get(id)!;
        Assert.Equal(DownloadStatus.Seeding, r.Status);
        Assert.Equal(50, r.UploadedBytes);
    }

    [Fact]
    public async Task Restore_Seeding_WithControlFile_AriaKeepsItsOwnCount()
    {
        // aria2 reloads the upload total from "<dir>\<name>.aria2" and counts it in the ratio: owing it again
        // would stop seeding early, and adding the record's total to aria2's would count it twice.
        var id = InsertTorrent(DownloadStatus.Seeding, total: 100, uploaded: 40);
        Directory.CreateDirectory(Path.Combine(_root, "dl"));
        File.WriteAllBytes(Path.Combine(_root, "dl", "Thing.aria2"), [0]);

        await _mgr.RestoreAsync();

        var job = Assert.Single(_aria.Jobs);
        Assert.Equal("1", job.Options["seed-ratio"]);
        job.Seeder = true;
        job.Upload = 50; // 40 from the control file + 10 this session
        await _mgr.PollOnceAsync();
        Assert.Equal(50, _store.Get(id)!.UploadedBytes);
    }

    [Fact]
    public async Task Restore_PickingFiles_ReaddedPaused_NoPicker()
    {
        var id = InsertTorrent(DownloadStatus.PickingFiles, total: 300, uploaded: 0);

        await _mgr.RestoreAsync();
        await _mgr.PollOnceAsync();

        var job = Assert.Single(_aria.Jobs);
        Assert.Equal("paused", job.Status);
        Assert.False(job.Options.ContainsKey("select-file"));
        Assert.Equal(DownloadStatus.PickingFiles, _store.Get(id)!.Status);
        Assert.Empty(_picks);
    }

    [Fact]
    public async Task ReopenPicker_PickingFiles_RaisesFilesNeeded_OtherwiseNothing()
    {
        var id = InsertTorrent(DownloadStatus.PickingFiles, total: 300, uploaded: 0);
        await _mgr.RestoreAsync();
        Assert.Empty(_picks);

        await _mgr.ReopenPickerAsync(id);

        var pick = Assert.Single(_picks);
        Assert.Equal(id, pick.Id);
        Assert.Equal(2, pick.Files.Count);

        await _mgr.StartTorrentAsync(id, [1], Path.Combine(_root, "dl"), start: false);
        await _mgr.ReopenPickerAsync(id);
        Assert.Single(_picks);
    }

    [Fact]
    public async Task Restore_GettingInfo_RedoesMetadata()
    {
        var (rec, _) = await _mgr.AddMagnetAsync($"magnet:?xt=urn:btih:{Hash}");
        var mgr2 = new DownloadManager(_store, _aria, () => _settings, TimeProvider.System, torrentsDir: TorrentsDir);
        _aria.Jobs.Clear();

        await mgr2.RestoreAsync();

        var job = Assert.Single(_aria.Jobs);
        Assert.Equal($"magnet:?xt=urn:btih:{Hash}", job.Uris![0]);
        Assert.Equal("true", job.Options["bt-metadata-only"]);
        Assert.Equal(DownloadStatus.GettingInfo, _store.Get(rec.Id)!.Status);
    }
}
