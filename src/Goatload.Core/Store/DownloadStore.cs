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
    private const string Columns = "id, kind, url, final_url, page_url, file_name, dir, category, status, total_bytes, done_bytes, is_private, created_at, finished_at, error, headers, streams_json, quality_height, info_hash, torrent_file, selected_files, uploaded_bytes";

    private readonly SqliteConnection _c;
    private readonly Lock _lock = new();

    public DownloadStore(string dbPath)
    {
        _c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = dbPath, Pooling = false }.ToString());
        _c.Open();
        Schema.Migrate(_c);
    }

    public void Dispose() => _c.Dispose();

    public long Insert(DownloadRecord r)
    {
        lock (_lock)
        {
            using var cmd = _c.CreateCommand();
            cmd.CommandText = """
                INSERT INTO downloads (kind, url, final_url, page_url, file_name, dir, category, status, total_bytes, done_bytes, is_private, created_at, finished_at, error, headers, streams_json, quality_height, info_hash, torrent_file, selected_files, uploaded_bytes)
                VALUES ($kind, $url, $final_url, $page_url, $file_name, $dir, $category, $status, $total_bytes, $done_bytes, $is_private, $created_at, $finished_at, $error, $headers, $streams_json, $quality_height, $info_hash, $torrent_file, $selected_files, $uploaded_bytes);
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
                    info_hash=$info_hash, torrent_file=$torrent_file, selected_files=$selected_files, uploaded_bytes=$uploaded_bytes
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

    public DownloadRecord? FindResumable(string url) =>
        Query("WHERE status IN ('Paused','Expired','Failed') AND done_bytes > 0 AND (url = $p OR final_url = $p) ORDER BY created_at DESC, id DESC LIMIT 1", url)
            .FirstOrDefault();

    public DownloadRecord? FindByInfoHash(string hash) =>
        Query("WHERE info_hash = $p COLLATE NOCASE LIMIT 1", hash).FirstOrDefault();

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
        return new DownloadRecord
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
        };
    }
}
