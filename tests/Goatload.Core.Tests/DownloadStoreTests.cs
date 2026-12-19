using System.Text;
using Goatload.Core.Files;
using Goatload.Core.Store;
using Microsoft.Data.Sqlite;

namespace Goatload.Core.Tests;

public sealed class DownloadStoreTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("goatload-db-").FullName;
    private string DbPath => Path.Combine(_dir, "goatload.db");
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private static readonly DateTimeOffset T0 = new(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);

    private static DownloadRecord Rec(string url = "https://x.test/a.zip", DownloadStatus status = DownloadStatus.Queued, long done = 0, DateTimeOffset? created = null) => new()
    {
        Kind = DownloadKind.File,
        Url = url,
        FileName = "a.zip",
        Dir = @"C:\dl",
        Category = Category.Compressed,
        Status = status,
        DoneBytes = done,
        CreatedAt = created ?? T0,
    };

    [Fact]
    public void InsertGet_RoundTripsAllFields()
    {
        using var store = new DownloadStore(DbPath);
        var r = new DownloadRecord
        {
            Kind = DownloadKind.Video, Url = "https://x.test/a", FinalUrl = "https://cdn.x.test/a", PageUrl = "https://x.test/page",
            FileName = "a b.mp4", Dir = @"C:\dl\Video", Category = Category.Video, Status = DownloadStatus.Paused,
            TotalBytes = 1234, DoneBytes = 99, IsPrivate = true, CreatedAt = T0, FinishedAt = T0.AddMinutes(3),
            Error = "boom", Headers = new RequestHeaders("a=b", "https://x.test/", "UA/1"),
        };
        var id = store.Insert(r);
        Assert.True(id > 0);
        Assert.Equal(r with { Id = id }, store.Get(id));
        Assert.Equal(@"C:\dl\Video\a b.mp4", store.Get(id)!.FullPath);
    }

    [Fact]
    public void Headers_AreNotStoredInPlaintext()
    {
        long id;
        using (var store = new DownloadStore(DbPath))
        {
            id = store.Insert(Rec() with { Headers = new RequestHeaders("sid=SECRET123", null, null) });
            Assert.Equal("sid=SECRET123", store.Get(id)!.Headers!.Cookie);

            using var c = new SqliteConnection($"Data Source={DbPath};Pooling=False");
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT headers FROM downloads WHERE id = $id";
            cmd.Parameters.AddWithValue("$id", id);
            var blob = (byte[])cmd.ExecuteScalar()!;
            Assert.DoesNotContain("SECRET123", Encoding.UTF8.GetString(blob));
        }
        foreach (var f in Directory.GetFiles(_dir))
            Assert.DoesNotContain("SECRET123", Encoding.UTF8.GetString(File.ReadAllBytes(f)));
    }

    [Fact]
    public void Finished_ClearsHeaders()
    {
        using var store = new DownloadStore(DbPath);
        var id = store.Insert(Rec() with { Headers = new RequestHeaders("a=b", null, null) });
        store.Update(store.Get(id)! with { Status = DownloadStatus.Finished });
        Assert.Null(store.Get(id)!.Headers);
    }

    [Fact]
    public void ListUnfinished_ReturnsQueuedDownloadingPaused_InCreatedOrder()
    {
        using var store = new DownloadStore(DbPath);
        var c = store.Insert(Rec(status: DownloadStatus.Paused, created: T0.AddMinutes(3)));
        var a = store.Insert(Rec(status: DownloadStatus.Downloading, created: T0.AddMinutes(1)));
        store.Insert(Rec(status: DownloadStatus.Finished, created: T0));
        store.Insert(Rec(status: DownloadStatus.Failed, created: T0));
        store.Insert(Rec(status: DownloadStatus.Expired, created: T0));
        var b = store.Insert(Rec(status: DownloadStatus.Queued, created: T0.AddMinutes(2)));
        Assert.Equal([a, b, c], store.ListUnfinished().Select(r => r.Id));
        Assert.Equal(6, store.ListAll().Count);
    }

    [Fact]
    public void FindResumable_MatchesUrlOrFinalUrl_OnlyWithProgress()
    {
        using var store = new DownloadStore(DbPath);
        store.Insert(Rec("https://x.test/a", DownloadStatus.Expired, done: 0));                 // no progress
        store.Insert(Rec("https://x.test/a", DownloadStatus.Downloading, done: 10));            // not resumable status
        var older = store.Insert(Rec("https://x.test/a", DownloadStatus.Failed, done: 5, created: T0));
        var newer = store.Insert(Rec("https://x.test/a", DownloadStatus.Expired, done: 5, created: T0.AddHours(1)));
        var byFinal = store.Insert(Rec("https://x.test/b", DownloadStatus.Paused, done: 5) with { FinalUrl = "https://cdn.x.test/b" });

        Assert.Equal(newer, store.FindResumable("https://x.test/a")!.Id);
        Assert.Equal(byFinal, store.FindResumable("https://cdn.x.test/b")!.Id);
        Assert.Null(store.FindResumable("https://x.test/none"));
        store.Delete(newer);
        Assert.Equal(older, store.FindResumable("https://x.test/a")!.Id);
    }

    [Fact]
    public void Migrate_FromEmpty_SetsUserVersion1()
    {
        using var c = new SqliteConnection($"Data Source={DbPath};Pooling=False");
        c.Open();
        Schema.Migrate(c);
        using var cmd = c.CreateCommand();
        cmd.CommandText = "PRAGMA user_version";
        Assert.Equal(1L, (long)cmd.ExecuteScalar()!);
        Assert.Equal(1, Schema.Current);
    }
}
