using System.Globalization;
using System.Text.Json;
using Goatload.Core.Files;
using Goatload.Core.Video;
using Microsoft.Data.Sqlite;

namespace Goatload.Core.Store;

/// <summary>One SQLite file, one connection, all calls serialized (the app calls in from the UI and pipe threads).</summary>
public sealed class DownloadStore : IDisposable
{
    private const string HeadersPurpose = "Goatload.headers";
    private const string PrivatePurpose = "Goatload.private";
    private const string Columns = "id, kind, url, final_url, page_url, file_name, dir, category, status, total_bytes, done_bytes, is_private, created_at, finished_at, error, headers, streams_json, quality_height, info_hash, torrent_file, selected_files, uploaded_bytes, sealed, keep_name";

    /// <summary>A private row's identifying fields, kept only DPAPI-sealed; its plain columns stay empty.</summary>
    private sealed record Sealed(string Url, string? FinalUrl, string? PageUrl, string FileName, string Dir, string? Error,
        IReadOnlyList<SniffedStream>? Streams, string? TorrentFile, string? InfoHash);

    private readonly SqliteConnection _c;
    private readonly Lock _lock = new();

    public DownloadStore(string dbPath)
    {
        _c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = dbPath, Pooling = false }.ToString());
        _c.Open();
        Schema.Migrate(_c);
        using var cmd = _c.CreateCommand();
        cmd.CommandText = "PRAGMA secure_delete=ON"; // a row turned private, or deleted, leaves no old text in freed pages
        cmd.ExecuteNonQuery();
        // Private rows stored before v4 are still plain text: seal them once (finished rows are never written again).
        var plain = Query("WHERE is_private = 1 AND sealed IS NULL");
        foreach (var r in plain) Update(r);
        if (plain.Count > 0) TruncateWal();
    }

    public void Dispose() => _c.Dispose();

    public long Insert(DownloadRecord r)
    {
        lock (_lock)
        {
            using var cmd = _c.CreateCommand();
            cmd.CommandText = """
                INSERT INTO downloads (kind, url, final_url, page_url, file_name, dir, category, status, total_bytes, done_bytes, is_private, created_at, finished_at, error, headers, streams_json, quality_height, info_hash, torrent_file, selected_files, uploaded_bytes, sealed, keep_name)
                VALUES ($kind, $url, $final_url, $page_url, $file_name, $dir, $category, $status, $total_bytes, $done_bytes, $is_private, $created_at, $finished_at, $error, $headers, $streams_json, $quality_height, $info_hash, $torrent_file, $selected_files, $uploaded_bytes, $sealed, $keep_name);
                SELECT last_insert_rowid();
                """;
            Bind(cmd, r);
            return (long)cmd.ExecuteScalar()!;
        }
    }

    public void Update(DownloadRecord r)
    {
        lock (_lock)
        {
            using var cmd = _c.CreateCommand();
            cmd.CommandText = """
                UPDATE downloads SET kind=$kind, url=$url, final_url=$final_url, page_url=$page_url, file_name=$file_name, dir=$dir,
                    category=$category, status=$status, total_bytes=$total_bytes, done_bytes=$done_bytes, is_private=$is_private,
                    created_at=$created_at, finished_at=$finished_at, error=$error, headers=$headers,
                    streams_json=$streams_json, quality_height=$quality_height,
                    info_hash=$info_hash, torrent_file=$torrent_file, selected_files=$selected_files, uploaded_bytes=$uploaded_bytes, sealed=$sealed, keep_name=$keep_name
                WHERE id=$id
                """;
            Bind(cmd, r);
            cmd.Parameters.AddWithValue("$id", r.Id);
            cmd.ExecuteNonQuery();
        }
    }

    public DownloadRecord? Get(long id) => Query("WHERE id = $p", id).FirstOrDefault();

    public IReadOnlyList<DownloadRecord> ListAll() => Query("ORDER BY created_at, id");

    public IReadOnlyList<DownloadRecord> ListUnfinished() =>
        Query("WHERE status IN ('Queued','Downloading','Paused','Joining','GettingInfo','PickingFiles','Seeding') ORDER BY created_at, id");

    // Private rows can only be matched once unsealed, so they all come back and the match is made here.
    /// <param name="privateOnly">A private catch: public rows never match.</param>
    public DownloadRecord? FindResumable(string url, bool privateOnly = false) =>
        Query("WHERE status IN ('Paused','Expired','Failed') AND done_bytes > 0 AND (url = $p OR final_url = $p OR sealed IS NOT NULL) ORDER BY created_at DESC, id DESC", url)
            .FirstOrDefault(r => (r.Url == url || r.FinalUrl == url) && (r.IsPrivate || !privateOnly));

    public DownloadRecord? FindByInfoHash(string hash) =>
        Query("WHERE info_hash = $p COLLATE NOCASE OR sealed IS NOT NULL ORDER BY id", hash)
            .FirstOrDefault(r => string.Equals(r.InfoHash, hash, StringComparison.OrdinalIgnoreCase));

    public void Delete(long id)
    {
        lock (_lock)
        {
            using var cmd = _c.CreateCommand();
            cmd.CommandText = "DELETE FROM downloads WHERE id = $id";
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>Reset PIN: every private record goes (their files stay where they are).</summary>
    public void DeletePrivate()
    {
        lock (_lock)
        {
            using var cmd = _c.CreateCommand();
            cmd.CommandText = "DELETE FROM downloads WHERE is_private = 1";
            cmd.ExecuteNonQuery();
        }
        TruncateWal();
    }

    /// <summary>Copies the WAL into the db and empties it, so no older frame keeps a row's text from before it was sealed.</summary>
    public void TruncateWal()
    {
        lock (_lock)
        {
            using var cmd = _c.CreateCommand();
            cmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE)";
            cmd.ExecuteNonQuery();
        }
    }

    private List<DownloadRecord> Query(string where, object? p = null)
    {
        lock (_lock)
        {
            using var cmd = _c.CreateCommand();
            cmd.CommandText = $"SELECT {Columns} FROM downloads {where}";
            if (p != null) cmd.Parameters.AddWithValue("$p", p);
            using var rd = cmd.ExecuteReader();
            var list = new List<DownloadRecord>();
            while (rd.Read()) list.Add(Read(rd));
            return list;
        }
    }

    private static void Bind(SqliteCommand cmd, DownloadRecord r)
    {
        object N(object? v) => v ?? DBNull.Value;
        byte[]? @sealed = null;
        if (r.IsPrivate)
        {
            @sealed = Secrets.Protect(JsonSerializer.SerializeToUtf8Bytes(
                new Sealed(r.Url, r.FinalUrl, r.PageUrl, r.FileName, r.Dir, r.Error, r.Streams, r.TorrentFile, r.InfoHash)), PrivatePurpose);
            // url, file_name and dir are NOT NULL columns: empty strings there.
            r = r with { Url = "", FinalUrl = null, PageUrl = null, FileName = "", Dir = "", Error = null, Streams = null, TorrentFile = null, InfoHash = null };
        }
        var headers = r.Status == DownloadStatus.Finished || r.Headers == null
            ? null
            : Secrets.Protect(JsonSerializer.SerializeToUtf8Bytes(r.Headers), HeadersPurpose);
        cmd.Parameters.AddWithValue("$kind", r.Kind.ToString());
        cmd.Parameters.AddWithValue("$url", r.Url);
        cmd.Parameters.AddWithValue("$final_url", N(r.FinalUrl));
        cmd.Parameters.AddWithValue("$page_url", N(r.PageUrl));
        cmd.Parameters.AddWithValue("$file_name", r.FileName);
        cmd.Parameters.AddWithValue("$dir", r.Dir);
        cmd.Parameters.AddWithValue("$category", r.Category.ToString());
        cmd.Parameters.AddWithValue("$status", r.Status.ToString());
        cmd.Parameters.AddWithValue("$total_bytes", N(r.TotalBytes));
        cmd.Parameters.AddWithValue("$done_bytes", r.DoneBytes);
        cmd.Parameters.AddWithValue("$is_private", r.IsPrivate ? 1 : 0);
        cmd.Parameters.AddWithValue("$created_at", r.CreatedAt.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$finished_at", N(r.FinishedAt?.ToString("O", CultureInfo.InvariantCulture)));
        cmd.Parameters.AddWithValue("$error", N(r.Error));
        cmd.Parameters.Add("$headers", SqliteType.Blob).Value = N(headers);
        cmd.Parameters.AddWithValue("$streams_json", N(r.Streams == null ? null : JsonSerializer.Serialize(r.Streams)));
        cmd.Parameters.AddWithValue("$quality_height", N(r.QualityHeight));
        cmd.Parameters.AddWithValue("$info_hash", N(r.InfoHash));
        cmd.Parameters.AddWithValue("$torrent_file", N(r.TorrentFile));
        cmd.Parameters.AddWithValue("$selected_files", N(r.SelectedFiles));
        cmd.Parameters.AddWithValue("$uploaded_bytes", r.UploadedBytes);
        cmd.Parameters.Add("$sealed", SqliteType.Blob).Value = N(@sealed);
        cmd.Parameters.AddWithValue("$keep_name", r.KeepName ? 1 : 0);
    }

    private static DownloadRecord Read(SqliteDataReader rd)
    {
        string? S(int i) => rd.IsDBNull(i) ? null : rd.GetString(i);
        RequestHeaders? headers = null;
        if (!rd.IsDBNull(15))
        {
            try { headers = JsonSerializer.Deserialize<RequestHeaders>(Secrets.Unprotect((byte[])rd[15], HeadersPurpose)); }
            catch (Exception e) when (e is System.Security.Cryptography.CryptographicException or JsonException) { } // another user's or a damaged blob: the job just has no headers
        }
        var rec = new DownloadRecord
        {
            Id = rd.GetInt64(0),
            Kind = Enum.Parse<DownloadKind>(rd.GetString(1)),
            Url = rd.GetString(2),
            FinalUrl = S(3),
            PageUrl = S(4),
            FileName = rd.GetString(5),
            Dir = rd.GetString(6),
            Category = Enum.TryParse<Category>(rd.GetString(7), out var c) ? c : Category.Other,
            Status = Enum.Parse<DownloadStatus>(rd.GetString(8)),
            TotalBytes = rd.IsDBNull(9) ? null : rd.GetInt64(9),
            DoneBytes = rd.GetInt64(10),
            IsPrivate = rd.GetInt64(11) != 0,
            CreatedAt = DateTimeOffset.Parse(rd.GetString(12), CultureInfo.InvariantCulture),
            FinishedAt = S(13) is { } f ? DateTimeOffset.Parse(f, CultureInfo.InvariantCulture) : null,
            Error = S(14),
            Headers = headers,
            Streams = S(16) is { } sj ? JsonSerializer.Deserialize<List<SniffedStream>>(sj) : null,
            QualityHeight = rd.IsDBNull(17) ? null : rd.GetInt32(17),
            InfoHash = S(18),
            TorrentFile = S(19),
            SelectedFiles = S(20),
            UploadedBytes = rd.GetInt64(21),
            KeepName = rd.GetInt64(23) != 0,
        };
        if (rd.IsDBNull(22)) return rec;
        Sealed? s = null;
        try { s = JsonSerializer.Deserialize<Sealed>(Secrets.Unprotect((byte[])rd[22], PrivatePurpose)); }
        catch (Exception e) when (e is System.Security.Cryptography.CryptographicException or JsonException) { } // another user's or a damaged blob: shown nameless
        return s == null ? rec : rec with
        {
            Url = s.Url, FinalUrl = s.FinalUrl, PageUrl = s.PageUrl, FileName = s.FileName, Dir = s.Dir, Error = s.Error,
            Streams = s.Streams, TorrentFile = s.TorrentFile, InfoHash = s.InfoHash,
        };
    }
}
