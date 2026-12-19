using Goatload.Core.Files;
using Goatload.Core.Store;
using Goatload.Core.Ui;

namespace Goatload.Core.Tests;

public sealed class FinishedToastsTests
{
    private static DownloadRecord Rec(long id, DownloadStatus status, long done = 0, long? total = 100, DownloadKind kind = DownloadKind.Torrent) => new()
    {
        Id = id, Kind = kind, Url = "magnet:?xt=urn:btih:x", FileName = "Thing", Dir = @"C:\dl", Category = Category.Torrents,
        Status = status, DoneBytes = done, TotalBytes = total, CreatedAt = DateTimeOffset.UnixEpoch,
    };

    [Fact]
    public void Torrent_ToastsWhenItStartsSeeding_NotWhenSeedingStops()
    {
        var t = new FinishedToasts([]);
        Assert.False(t.ShouldNotify(Rec(1, DownloadStatus.Downloading)));
        Assert.True(t.ShouldNotify(Rec(1, DownloadStatus.Seeding, 100)));
        Assert.False(t.ShouldNotify(Rec(1, DownloadStatus.Seeding, 100)));
        Assert.False(t.ShouldNotify(Rec(1, DownloadStatus.Finished, 100)));
    }

    [Fact]
    public void File_ToastsWhenFinished()
    {
        var t = new FinishedToasts([]);
        Assert.False(t.ShouldNotify(Rec(2, DownloadStatus.Downloading, 100, kind: DownloadKind.File)));
        Assert.True(t.ShouldNotify(Rec(2, DownloadStatus.Finished, 100, kind: DownloadKind.File)));
    }

    [Fact]
    public void AlreadyDoneAtStartup_NeverToasts()
    {
        // Restore marks a paid-up seed Finished; a re-added seed may show Queued a moment; a paused seed is resumed.
        var t = new FinishedToasts([Rec(1, DownloadStatus.Seeding, 100), Rec(2, DownloadStatus.Paused, 100), Rec(3, DownloadStatus.Finished, 100)]);
        Assert.False(t.ShouldNotify(Rec(1, DownloadStatus.Finished, 100)));
        Assert.False(t.ShouldNotify(Rec(1, DownloadStatus.Queued, 100)));
        Assert.False(t.ShouldNotify(Rec(1, DownloadStatus.Seeding, 100)));
        Assert.False(t.ShouldNotify(Rec(2, DownloadStatus.Seeding, 100)));
        Assert.False(t.ShouldNotify(Rec(3, DownloadStatus.Finished, 100)));
    }

    [Fact]
    public void UnfinishedAtStartup_ToastsWhenDone()
    {
        var t = new FinishedToasts([Rec(1, DownloadStatus.Paused, 40), Rec(2, DownloadStatus.Queued, 0, total: null)]);
        Assert.True(t.ShouldNotify(Rec(1, DownloadStatus.Seeding, 100)));
        Assert.True(t.ShouldNotify(Rec(2, DownloadStatus.Finished, 100)));
    }

    [Fact]
    public void ReusedId_NewDownload_StillToasts()
    {
        // SQLite hands a deleted row's id to the next insert: a new download with an old id is still new.
        var t = new FinishedToasts([Rec(5, DownloadStatus.Finished, 100)]);
        var reused = Rec(5, DownloadStatus.Finished, 100, kind: DownloadKind.File) with { CreatedAt = DateTimeOffset.UnixEpoch.AddDays(1) };
        Assert.True(t.ShouldNotify(reused));
        Assert.False(t.ShouldNotify(reused));
    }
}
