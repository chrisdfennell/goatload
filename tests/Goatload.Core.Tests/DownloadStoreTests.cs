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
    public void Migrate_FromEmpty_SetsCurrentVersion()
    {
        using var c = new SqliteConnection($"Data Source={DbPath};Pooling=False");
        c.Open();
        Schema.Migrate(c);
        using var cmd = c.CreateCommand();
        cmd.CommandText = "PRAGMA user_version";
        Assert.Equal(4L, (long)cmd.ExecuteScalar()!);
        Assert.Equal(4, Schema.Current);
    }

    [Fact]
    public void Migrate_V1ToV2_KeepsRows()
    {
        using (var c = new SqliteConnection($"Data Source={DbPath};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            // The M1 (v1) table exactly as M1 created it, with one row.
            cmd.CommandText = """
                CREATE TABLE downloads(id INTEGER PRIMARY KEY, kind TEXT NOT NULL, url TEXT NOT NULL, final_url TEXT, page_url TEXT,
                    file_name TEXT NOT NULL, dir TEXT NOT NULL, category TEXT NOT NULL, status TEXT NOT NULL, total_bytes INTEGER,
                    done_bytes INTEGER NOT NULL DEFAULT 0, is_private INTEGER NOT NULL DEFAULT 0, created_at TEXT NOT NULL,
                    finished_at TEXT, error TEXT, headers BLOB);
                INSERT INTO downloads(kind, url, file_name, dir, category, status, done_bytes, created_at)
                    VALUES ('File', 'https://x.test/old.zip', 'old.zip', 'C:\dl', 'Compressed', 'Paused', 42, '2026-12-19T10:00:00.0000000+00:00');
                PRAGMA user_version = 1;
                """;
            cmd.ExecuteNonQuery();
        }
        using var store = new DownloadStore(DbPath);
        var r = Assert.Single(store.ListAll());
        Assert.Equal("https://x.test/old.zip", r.Url);
        Assert.Equal(42, r.DoneBytes);
        Assert.Null(r.Streams);
        Assert.Null(r.QualityHeight);
        var id = store.Insert(Rec() with { QualityHeight = 720 });
        Assert.Equal(720, store.Get(id)!.QualityHeight);
    }

    [Fact]
    public void Migrate_V2ToV3_KeepsRows()
    {
        using (var c = new SqliteConnection($"Data Source={DbPath};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE downloads(id INTEGER PRIMARY KEY, kind TEXT NOT NULL, url TEXT NOT NULL, final_url TEXT, page_url TEXT,
                    file_name TEXT NOT NULL, dir TEXT NOT NULL, category TEXT NOT NULL, status TEXT NOT NULL, total_bytes INTEGER,
                    done_bytes INTEGER NOT NULL DEFAULT 0, is_private INTEGER NOT NULL DEFAULT 0, created_at TEXT NOT NULL,
                    finished_at TEXT, error TEXT, headers BLOB, streams_json TEXT, quality_height INTEGER);
                INSERT INTO downloads(kind, url, file_name, dir, category, status, done_bytes, created_at)
                    VALUES ('File', 'https://x.test/old.zip', 'old.zip', 'C:\dl', 'Compressed', 'Paused', 42, '2026-12-19T10:00:00.0000000+00:00');
                PRAGMA user_version = 2;
                """;
            cmd.ExecuteNonQuery();
        }
        using var store = new DownloadStore(DbPath);
        var r = Assert.Single(store.ListAll());
        Assert.Equal(42, r.DoneBytes);
        Assert.Null(r.InfoHash);
        Assert.Null(r.TorrentFile);
        Assert.Null(r.SelectedFiles);
        Assert.Equal(0, r.UploadedBytes);
    }

    [Fact]
    public void Torrent_Fields_RoundTrip_AndFindByInfoHash()
    {
        using var store = new DownloadStore(DbPath);
        var id = store.Insert(Rec() with { Kind = DownloadKind.Torrent, Status = DownloadStatus.Seeding, InfoHash = "abc123", TorrentFile = @"C:\x\a.torrent", SelectedFiles = "1,3", UploadedBytes = 777 });
        store.Insert(Rec());
        var r = store.Get(id)!;
        Assert.Equal(("abc123", @"C:\x\a.torrent", "1,3", 777L), (r.InfoHash, r.TorrentFile, r.SelectedFiles, r.UploadedBytes));
        store.Update(r with { UploadedBytes = 900 });
        Assert.Equal(900, store.FindByInfoHash("abc123")!.UploadedBytes);
        Assert.Equal(id, store.FindByInfoHash("ABC123")!.Id);
        Assert.Null(store.FindByInfoHash("nope"));
    }

    [Fact]
    public void Video_StreamsAndCookies_RoundTrip()
    {
        using var store = new DownloadStore(DbPath);
        var streams = new[] { new Goatload.Core.Video.SniffedStream(new Uri("https://media.test/m.m3u8"), "hls", null), new Goatload.Core.Video.SniffedStream(new Uri("https://media.test/a.mp4"), "file", 99) };
        var cookies = new[] { new BrowserCookie(".media.test", false, "/", true, 1893456000, "sid", "SECRETCOOKIE") };
        var id = store.Insert(Rec() with { Kind = DownloadKind.Video, Streams = streams, QualityHeight = 360, Headers = new RequestHeaders(null, null, "UA/1", cookies) });
        var r = store.Get(id)!;
        Assert.Equal(streams, r.Streams);
        Assert.Equal(cookies, r.Headers!.CookieList);
        Assert.Equal(DownloadStatus.Joining, store.Get(store.Insert(Rec() with { Status = DownloadStatus.Joining }))!.Status);
        Assert.Contains(store.ListUnfinished(), x => x.Status == DownloadStatus.Joining);

        using var c = new SqliteConnection($"Data Source={DbPath};Pooling=False");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT headers FROM downloads WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id);
        Assert.DoesNotContain("SECRETCOOKIE", Encoding.UTF8.GetString((byte[])cmd.ExecuteScalar()!));
    }

    [Fact]
    public void Migrate_V3ToV4_SealsPrivateRows()
    {
        using (var c = new SqliteConnection($"Data Source={DbPath};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            // A v3 database where M2/M3 already stored a private video and a public file, both plain.
            cmd.CommandText = """
                CREATE TABLE downloads(id INTEGER PRIMARY KEY, kind TEXT NOT NULL, url TEXT NOT NULL, final_url TEXT, page_url TEXT,
                    file_name TEXT NOT NULL, dir TEXT NOT NULL, category TEXT NOT NULL, status TEXT NOT NULL, total_bytes INTEGER,
                    done_bytes INTEGER NOT NULL DEFAULT 0, is_private INTEGER NOT NULL DEFAULT 0, created_at TEXT NOT NULL,
                    finished_at TEXT, error TEXT, headers BLOB, streams_json TEXT, quality_height INTEGER,
                    info_hash TEXT, torrent_file TEXT, selected_files TEXT, uploaded_bytes INTEGER NOT NULL DEFAULT 0);
                INSERT INTO downloads(kind, url, page_url, file_name, dir, category, status, done_bytes, is_private, created_at)
                    VALUES ('Video', 'https://example.com/v/1', 'https://example.com/v/1', 'secret-clip.mp4', 'C:\hush', 'Video', 'Finished', 42, 1, '2026-12-19T10:00:00.0000000+00:00');
                INSERT INTO downloads(kind, url, file_name, dir, category, status, done_bytes, created_at)
                    VALUES ('File', 'https://x.test/old.zip', 'old.zip', 'C:\dl', 'Compressed', 'Paused', 7, '2026-12-19T10:00:00.0000000+00:00');
                PRAGMA user_version = 3;
                """;
            cmd.ExecuteNonQuery();
        }
        using var store = new DownloadStore(DbPath);
        var rows = store.ListAll();
        Assert.Equal(2, rows.Count);
        var priv = rows.Single(r => r.IsPrivate);
        Assert.Equal(("https://example.com/v/1", "secret-clip.mp4", @"C:\hush", 42L), (priv.Url, priv.FileName, priv.Dir, priv.DoneBytes));
        Assert.Equal("https://x.test/old.zip", rows.Single(r => !r.IsPrivate).Url);
        AssertNotOnDisk("secret-clip.mp4", "example.com", "hush");
    }

    private static DownloadRecord Private() => new()
    {
        Kind = DownloadKind.Torrent, Url = "https://example.com/v/1", FinalUrl = "https://cdn.example.com/v/1", PageUrl = "https://example.com/page",
        FileName = "secret-clip.mp4", Dir = @"C:\hush\stash", Category = Category.Video, Status = DownloadStatus.Paused, DoneBytes = 5,
        TotalBytes = 10, IsPrivate = true, CreatedAt = T0, Error = "secret-error", InfoHash = "secrethash", TorrentFile = @"C:\t\secret.torrent",
        Streams = [new Goatload.Core.Video.SniffedStream(new Uri("https://media.example.com/secret.m3u8"), "hls", null)],
        Headers = new RequestHeaders("a=b", null, "UA/1"),
    };

    [Fact]
    public void PrivateRow_DbBytesHaveNoNameOrUrl()
    {
        using var store = new DownloadStore(DbPath);
        var id = store.Insert(Private());
        store.Update(store.Get(id)! with { DoneBytes = 6 });
        using (var c = new SqliteConnection($"Data Source={DbPath};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "PRAGMA wal_checkpoint(FULL)";
            cmd.ExecuteNonQuery();
        }
        AssertNotOnDisk("secret-clip.mp4", "https://example.com/v/1", "example.com", "hush", "secret");
    }

    /// <summary>None of the texts in the db or WAL file bytes (read while the store may still have them open).</summary>
    private void AssertNotOnDisk(params string[] secrets)
    {
        foreach (var f in new[] { DbPath, DbPath + "-wal" }.Where(File.Exists))
        {
            using var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var ms = new MemoryStream();
            fs.CopyTo(ms);
            var text = Encoding.UTF8.GetString(ms.ToArray());
            foreach (var secret in secrets) Assert.DoesNotContain(secret, text);
        }
    }

    [Fact]
    public void PrivateRow_RoundTrips()
    {
        using var store = new DownloadStore(DbPath);
        var id = store.Insert(Private());
        var got = store.Get(id)!;
        Assert.Equal(Private().Streams, got.Streams);
        Assert.Equal(Private() with { Id = id, Streams = got.Streams }, got); // records compare lists by reference
        Assert.Equal(got.Url, Assert.Single(store.ListAll()).Url);
        Assert.Equal(id, Assert.Single(store.ListUnfinished()).Id);
        Assert.Equal(id, store.FindByInfoHash("SECRETHASH")!.Id);

        // Turned back public, the plain columns hold the values again.
        store.Update(got with { IsPrivate = false });
        var pubAgain = store.Get(id)!;
        Assert.Equal(got with { IsPrivate = false, Streams = pubAgain.Streams }, pubAgain);
        Assert.Equal(Private().Streams, pubAgain.Streams);

        var pub = store.Insert(Rec());
        store.Insert(Private());
        store.DeletePrivate();
        Assert.Equal([id, pub], store.ListAll().Select(r => r.Id).Order());
    }

    [Fact]
    public void FindResumable_FindsPrivate()
    {
        using var store = new DownloadStore(DbPath);
        store.Insert(Rec("https://example.com/v/1", DownloadStatus.Paused, done: 5, created: T0));
        var priv = store.Insert(Private() with { CreatedAt = T0.AddHours(1) });
        store.Insert(Private() with { Url = "https://example.org/other", FinalUrl = null, CreatedAt = T0.AddHours(2) });
        Assert.Equal(priv, store.FindResumable("https://example.com/v/1")!.Id);
        Assert.Equal(priv, store.FindResumable("https://cdn.example.com/v/1")!.Id);
        Assert.Null(store.FindResumable("https://example.com/none"));
    }

    [Fact]
    public void Migrate_V3ToV4_ExistingRowsStayPublic()
    {
        using (var c = new SqliteConnection($"Data Source={DbPath};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE downloads(id INTEGER PRIMARY KEY, kind TEXT NOT NULL, url TEXT NOT NULL, final_url TEXT, page_url TEXT,
                    file_name TEXT NOT NULL, dir TEXT NOT NULL, category TEXT NOT NULL, status TEXT NOT NULL, total_bytes INTEGER,
                    done_bytes INTEGER NOT NULL DEFAULT 0, is_private INTEGER NOT NULL DEFAULT 0, created_at TEXT NOT NULL,
                    finished_at TEXT, error TEXT, headers BLOB, streams_json TEXT, quality_height INTEGER,
                    info_hash TEXT, torrent_file TEXT, selected_files TEXT, uploaded_bytes INTEGER NOT NULL DEFAULT 0);
                INSERT INTO downloads(kind, url, file_name, dir, category, status, done_bytes, created_at, info_hash)
                    VALUES ('Torrent', 'magnet:?xt=urn:btih:abc', 'old', 'C:\dl', 'Torrents', 'Paused', 42, '2026-12-19T10:00:00.0000000+00:00', 'abc');
                PRAGMA user_version = 3;
                """;
            cmd.ExecuteNonQuery();
        }
        using (var store = new DownloadStore(DbPath))
        {
            var r = Assert.Single(store.ListAll());
            Assert.False(r.IsPrivate);
            Assert.Equal(("magnet:?xt=urn:btih:abc", "old", @"C:\dl", 42L), (r.Url, r.FileName, r.Dir, r.DoneBytes));
            Assert.Equal(r.Id, store.FindByInfoHash("abc")!.Id);
            store.Update(r with { DoneBytes = 43 });
        }
        using var c2 = new SqliteConnection($"Data Source={DbPath};Pooling=False");
        c2.Open();
        using var q = c2.CreateCommand();
        q.CommandText = "SELECT url, sealed IS NULL FROM downloads";
        using var rd = q.ExecuteReader();
        Assert.True(rd.Read());
        Assert.Equal("magnet:?xt=urn:btih:abc", rd.GetString(0));
        Assert.Equal(1L, rd.GetInt64(1));
    }

    [Fact]
    public void PublicRowTurnedPrivate_AfterTruncateWal_LeavesNoOldText()
    {
        using var store = new DownloadStore(DbPath);
        var id = store.Insert(Private() with { IsPrivate = false });
        store.Insert(Private() with { IsPrivate = false, Url = "https://example.org/gone", FileName = "gone-clip.mp4" });
        store.Update(store.Get(id)! with { IsPrivate = true });
        store.Insert(Private());
        store.DeletePrivate(); // also truncates the WAL
        var id3 = store.Insert(Private() with { IsPrivate = false, Url = "https://example.org/later", FileName = "later-clip.mp4" });
        store.Update(store.Get(id3)! with { IsPrivate = true });
        store.TruncateWal();
        AssertNotOnDisk("secret-clip.mp4", "https://example.com/v/1", "later-clip.mp4", "example.org/later");
    }
}
