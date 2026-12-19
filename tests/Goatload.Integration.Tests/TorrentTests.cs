using Goatload.Core;
using Goatload.Core.Downloads;
using Goatload.Core.Store;

namespace Goatload.Integration.Tests;

/// <summary>Real aria2, a locally built private torrent, data only from the test server's web seed.</summary>
public sealed class TorrentTests
{
    private const string Name = "goatpack";
    private static readonly byte[] A = Data(1024 * 1024, 1);
    private static readonly byte[] B = Data(2 * 1024 * 1024, 2);

    private static byte[] Data(int size, int seed)
    {
        var b = new byte[size];
        new Random(seed).NextBytes(b);
        return b;
    }

    private static async Task<(Harness h, byte[] torrent)> StartAsync(double? seedRatio)
    {
        var h = await Harness.StartAsync();
        h.Settings = new Settings { DownloadRoot = Path.Combine(h.Root, "root"), SeedRatio = seedRatio };
        var src = Path.Combine(h.Root, "seedsrc");
        Directory.CreateDirectory(Path.Combine(src, Name));
        await File.WriteAllBytesAsync(Path.Combine(src, Name, "a.bin"), A);
        await File.WriteAllBytesAsync(Path.Combine(src, Name, "b.bin"), B);
        h.Server.MapStatic("/seed", src);
        // 256 KiB pieces: a.bin is exactly 4 pieces, so no piece spans both files.
        var torrent = TorrentBuilder.Build(Name, [("a.bin", A), ("b.bin", B)], 256 * 1024, h.Server.Url("/seed/"));
        return (h, torrent);
    }

    [Fact]
    public async Task SelectOnlySecond_DownloadsOnlyIt()
    {
        var (h, torrent) = await StartAsync(seedRatio: null);
        await using var _ = h;
        var picks = new List<long>();
        h.Manager.FilesNeeded += (id, files) => picks.Add(id);

        var (rec, again) = await h.Manager.AddTorrentFileAsync(torrent);
        Assert.False(again);
        Assert.Equal([rec.Id], picks);
        Assert.Equal(DownloadStatus.PickingFiles, rec.Status);
        Assert.Equal(Name, rec.FileName);
        Assert.Matches("^[0-9a-f]{40}$", rec.InfoHash!);

        await h.Manager.StartTorrentAsync(rec.Id, [2], h.DownloadDir, start: true);
        var done = await h.WaitAsync(rec.Id, r => r.Status is DownloadStatus.Finished or DownloadStatus.Failed);

        Assert.Equal(DownloadStatus.Finished, done.Status);
        Assert.Equal(B.Length, done.TotalBytes);
        Assert.Equal(Harness.HashOf(Path.Combine(h.Root, "seedsrc", Name, "b.bin")), Harness.HashOf(Path.Combine(h.DownloadDir, Name, "b.bin")));
        Assert.False(File.Exists(Path.Combine(h.DownloadDir, Name, "a.bin")));
    }

    [Fact]
    public async Task Complete_ShowsSeeding()
    {
        var (h, torrent) = await StartAsync(seedRatio: 1.0);
        await using var _ = h;
        var (rec, _) = await h.Manager.AddTorrentFileAsync(torrent);

        await h.Manager.StartTorrentAsync(rec.Id, [1, 2], h.DownloadDir, start: true);
        await h.WaitAsync(rec.Id, r => r.TotalBytes > 0 && r.DoneBytes == r.TotalBytes || r.Status == DownloadStatus.Failed);
        var seeding = await h.WaitAsync(rec.Id, r => r.Status is DownloadStatus.Seeding or DownloadStatus.Failed or DownloadStatus.Finished, seconds: 30);

        Assert.Equal(DownloadStatus.Seeding, seeding.Status);
        Assert.Equal(A.Length + B.Length, seeding.DoneBytes);
        Assert.Equal(Harness.HashOf(Path.Combine(h.Root, "seedsrc", Name, "a.bin")), Harness.HashOf(Path.Combine(h.DownloadDir, Name, "a.bin")));
    }

    [Fact]
    public async Task Seeding_NeverTakesADownloadSlot()
    {
        var (h, torrent) = await StartAsync(seedRatio: 1.0);
        await using var _ = h;
        // One slot: a seeding torrent that counted would keep every other download waiting.
        h.Settings = h.Settings with { MaxConcurrent = 1 };
        await h.Aria.DisposeAsync();
        h.Aria = await Aria2Fixture.StartAsync(maxConcurrent: 1);
        h.Manager = h.NewManager();
        var (rec, _) = await h.Manager.AddTorrentFileAsync(torrent);
        await h.Manager.StartTorrentAsync(rec.Id, [1, 2], h.DownloadDir, start: true);
        await h.WaitAsync(rec.Id, r => r.Status is DownloadStatus.Seeding or DownloadStatus.Failed or DownloadStatus.Finished);
        Assert.Equal(DownloadStatus.Seeding, h.Get(rec.Id).Status);

        var plain = await h.Manager.AddAsync(h.File($"/seed/{Name}/a.bin", "plain.bin"), start: true);
        Assert.Equal(DownloadStatus.Finished, (await h.WaitFinishedAsync(plain.Id)).Status);

        // After a restart the seeding torrent is re-added as running: still no slot taken.
        await h.Aria.DisposeAsync();
        h.Aria = await Aria2Fixture.StartAsync(maxConcurrent: 1);
        h.Manager = h.NewManager();
        await h.Manager.RestoreAsync();
        await h.WaitAsync(rec.Id, r => r.Status is DownloadStatus.Seeding or DownloadStatus.Failed or DownloadStatus.Finished, seconds: 30);
        var plain2 = await h.Manager.AddAsync(h.File($"/seed/{Name}/b.bin", "plain2.bin"), start: true);
        Assert.Equal(DownloadStatus.Finished, (await h.WaitFinishedAsync(plain2.Id)).Status);
        Assert.Equal(DownloadStatus.Seeding, h.Get(rec.Id).Status);
    }

    [Fact]
    public async Task NameWindowsForbids_RecordUsesAriasFolderName()
    {
        await using var h = await Harness.StartAsync();
        h.Settings = new Settings { DownloadRoot = Path.Combine(h.Root, "root") };
        var torrent = TorrentBuilder.Build("Show: S01?", [("ep:1.txt", A)], 256 * 1024, h.Server.Url("/seed/"));

        var (rec, _) = await h.Manager.AddTorrentFileAsync(torrent);
        await h.Manager.StartTorrentAsync(rec.Id, [1], h.DownloadDir, start: false);

        Assert.Equal("Show%3A S01%3F", rec.FileName);
        Assert.Equal(Path.Combine(h.DownloadDir, "Show%3A S01%3F"), h.Get(rec.Id).FullPath);
    }

    [Fact]
    public async Task Seeding_AfterRestart_SeedsAgain()
    {
        var (h, torrent) = await StartAsync(seedRatio: 1.0);
        await using var _ = h;
        var (rec, _) = await h.Manager.AddTorrentFileAsync(torrent);
        await h.Manager.StartTorrentAsync(rec.Id, [1, 2], h.DownloadDir, start: true);
        await h.WaitAsync(rec.Id, r => r.Status is DownloadStatus.Seeding or DownloadStatus.Failed or DownloadStatus.Finished);

        await h.Aria.DisposeAsync();
        h.Aria = await Aria2Fixture.StartAsync();
        h.Manager = h.NewManager();
        await h.Manager.RestoreAsync();
        var again = await h.WaitAsync(rec.Id, r => r.Status is DownloadStatus.Seeding or DownloadStatus.Failed or DownloadStatus.Finished, seconds: 30);

        Assert.Equal(DownloadStatus.Seeding, again.Status);
        Assert.Equal(A.Length + B.Length, again.DoneBytes);
        Assert.Equal(Harness.HashOf(Path.Combine(h.Root, "seedsrc", Name, "b.bin")), Harness.HashOf(Path.Combine(h.DownloadDir, Name, "b.bin")));
    }

    [Fact]
    public async Task EngineRestart_SameManager_SeedsAgain()
    {
        var (h, torrent) = await StartAsync(seedRatio: 1.0);
        await using var _ = h;
        var (rec, _) = await h.Manager.AddTorrentFileAsync(torrent);
        await h.Manager.StartTorrentAsync(rec.Id, [1, 2], h.DownloadDir, start: true);
        await h.WaitAsync(rec.Id, r => r.Status is DownloadStatus.Seeding or DownloadStatus.Failed or DownloadStatus.Finished);

        // A BitTorrent port change: the same manager (and the window's rows) carry on with a new aria2.
        await h.Manager.RestartEngineAsync(async () =>
        {
            await h.Aria.DisposeAsync();
            h.Aria = await Aria2Fixture.StartAsync();
            return h.Aria.Client;
        });
        var again = await h.WaitAsync(rec.Id, r => r.Status is DownloadStatus.Seeding or DownloadStatus.Failed or DownloadStatus.Finished, seconds: 30);

        Assert.Equal(DownloadStatus.Seeding, again.Status);
        Assert.Single(await h.Aria.Client.TellAllAsync());
    }

    [Fact]
    public async Task ExistingFolder_GoesToSuffixedFolder()
    {
        var (h, torrent) = await StartAsync(seedRatio: null);
        await using var _ = h;
        var old = Path.Combine(h.DownloadDir, Name, "a.bin");
        Directory.CreateDirectory(Path.GetDirectoryName(old)!);
        byte[] marker = [1, 2, 3, 4];
        await File.WriteAllBytesAsync(old, marker);
        var (rec, _) = await h.Manager.AddTorrentFileAsync(torrent);

        await h.Manager.StartTorrentAsync(rec.Id, [1, 2], h.DownloadDir, start: true);
        var done = await h.WaitAsync(rec.Id, r => r.Status is DownloadStatus.Finished or DownloadStatus.Failed);

        Assert.Equal(DownloadStatus.Finished, done.Status);
        Assert.Equal(marker, await File.ReadAllBytesAsync(old));
        var moved = Path.Combine(h.DownloadDir, Name + " (2)", Name);
        Assert.Equal(moved, done.FullPath);
        Assert.Equal(Harness.HashOf(Path.Combine(h.Root, "seedsrc", Name, "a.bin")), Harness.HashOf(Path.Combine(moved, "a.bin")));
        Assert.Equal(Harness.HashOf(Path.Combine(h.Root, "seedsrc", Name, "b.bin")), Harness.HashOf(Path.Combine(moved, "b.bin")));
    }

    [Fact]
    public async Task SameTorrentTwice_AlreadyThere()
    {
        var (h, torrent) = await StartAsync(seedRatio: null);
        await using var _ = h;
        var first = await h.Manager.AddTorrentFileAsync(torrent);

        var second = await h.Manager.AddTorrentFileAsync(torrent);
        var magnet = await h.Manager.AddMagnetAsync("magnet:?xt=urn:btih:" + first.Record.InfoHash);

        Assert.True(second.AlreadyThere);
        Assert.True(magnet.AlreadyThere);
        Assert.Equal(first.Record.Id, second.Record.Id);
        Assert.Single(h.Store.ListAll());
        Assert.Single(await h.Aria.Client.TellAllAsync());
    }

    [Fact]
    public async Task Cancel_LeavesNothing()
    {
        var (h, torrent) = await StartAsync(seedRatio: null);
        await using var _ = h;
        var (rec, _) = await h.Manager.AddTorrentFileAsync(torrent);
        Assert.True(File.Exists(rec.TorrentFile));

        await h.Manager.CancelTorrentAsync(rec.Id);

        Assert.Empty(h.Store.ListAll());
        Assert.False(File.Exists(rec.TorrentFile));
        Assert.Empty(await h.Aria.Client.TellAllAsync());
        Assert.False(Directory.Exists(h.Settings.FolderFor(Goatload.Core.Files.Category.Torrents)) &&
                     Directory.EnumerateFileSystemEntries(h.Settings.FolderFor(Goatload.Core.Files.Category.Torrents)).Any());
    }
}
