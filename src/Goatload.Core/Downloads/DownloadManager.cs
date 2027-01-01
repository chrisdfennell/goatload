using System.Globalization;
using System.Text.RegularExpressions;
using Goatload.Core.Aria2;
using Goatload.Core.Files;
using Goatload.Core.Private;
using Goatload.Core.Store;
using Goatload.Core.Torrents;
using Goatload.Core.Video;

namespace Goatload.Core.Downloads;

public sealed record NewDownload(
    string Url, string? FinalUrl, string? PageUrl, string FileName, string Dir, Category Category,
    RequestHeaders? Headers, bool IsPrivate = false, bool KeepName = false);

public sealed record AddTorrentResult(DownloadRecord Record, bool AlreadyThere);

/// <summary>A .torrent (or magnet) Goatload won't add; the message is meant for Chris as is.</summary>
public sealed class NotATorrentException(string message = NotATorrentException.Text, Exception? inner = null) : Exception(message, inner)
{
    public const string Text = "Not a torrent file";
}

/// <summary>The private folder can't be made (its drive is gone); the message names nothing.</summary>
public sealed class PrivateFolderMissingException(Exception inner) : IOException("The private folder can't be reached", inner);

public sealed record DownloadSnapshot(DownloadRecord Record, long SpeedBps, int Connections, string? Bitfield, int NumPieces);

/// <summary>
/// Owns the link between store records and aria2 jobs (files) and yt-dlp runs (videos). GIDs and runs live only
/// in memory: after a restart <see cref="RestoreAsync"/> re-adds every unfinished record from the store.
/// </summary>
/// <param name="torrentsDir">Saved .torrent files and magnet metadata; default <c>AppPaths.Data\torrents</c>.</param>
public sealed class DownloadManager(DownloadStore store, IAria2 aria2, Func<Settings> settings, TimeProvider time, VideoJobRunner? video = null,
    string? torrentsDir = null)
{
    public const int MaxTorrentBytes = 16 * 1024 * 1024;

    /// <summary>One running yt-dlp job; progress fields are written by its output readers, read by the poll.</summary>
    private sealed class VideoJob
    {
        public readonly CancellationTokenSource Cts = new();
        public Task<VideoResult> Run = null!;
        public long Done, Speed;
        public long? Total;
        public volatile bool Joining;
    }

    private readonly Dictionary<long, VideoJob> _videos = [];
    private bool _stopping;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<long, string> _gidById = [];
    private readonly Dictionary<string, long> _idByGid = [];
    private Dictionary<string, Aria2Status> _lastStatus = [];
    /// <summary>aria2's max-concurrent-downloads as last set by the poll; 0 = not set on this aria2 yet.</summary>
    private int _slots;
    private IReadOnlyList<DownloadSnapshot> _current = [];
    private readonly Dictionary<long, List<string>> _notes = [];
    /// <summary>Torrents: bytes uploaded before this aria2 job that aria2 doesn't count itself, per gid.</summary>
    private readonly Dictionary<string, long> _uploadedBefore = [];
    /// <summary>Raised after the gate is released, so a handler may call back into the manager.</summary>
    private readonly List<(long Id, IReadOnlyList<Aria2File> Files)> _filesNeeded = [];
    /// <summary>Set inside the gate when a private row was held for its folder; <see cref="PrivateFolderMissing"/> follows once.</summary>
    private bool _folderMissing;

    private string TorrentsDir => torrentsDir ?? Path.Combine(AppPaths.Data, "torrents");

    public const string ExpiredMessage = "Link expired, click the link again";
    public const string RefusedMessage = "The site refused this link, it may have expired. Open the page and press Download again";
    /// <summary>The Error of a private row held before it ever ran (not shown: the row is Paused); sealed like the rest.</summary>
    private const string NeverSent = "Waiting for the private folder";
    // aria2 error codes: 3 resource not found, 22 bad HTTP status (403 and the like), 24 authorization failed.
    private static readonly HashSet<string> ExpiredCodes = ["3", "22", "24"];

    public event Action<IReadOnlyList<DownloadSnapshot>>? Changed;
    /// <summary>A torrent's file list is known: open the picker (then StartTorrentAsync or CancelTorrentAsync).</summary>
    public event Action<long, IReadOnlyList<Aria2File>>? FilesNeeded;
    /// <summary>A private download was held Paused because its folder can't be made (its drive is gone). Names nothing.</summary>
    public event Action? PrivateFolderMissing;

    public IReadOnlyList<DownloadSnapshot> Current => Volatile.Read(ref _current);
    public long TotalSpeedBps => Current.Sum(s => s.SpeedBps);

    /// <summary>Startup: hand every unfinished record back to aria2 (paused ones stay paused).</summary>
    public Task RestoreAsync() => Locked(RestoreAllAsync);

    /// <summary>
    /// Swaps in a new aria2 (a BitTorrent port change): <paramref name="restart"/> stops the old one and returns the new
    /// client; then every unfinished record is handed to it as at startup. Nothing else touches aria2 meanwhile.
    /// </summary>
    public Task RestartEngineAsync(Func<Task<IAria2>> restart) => Locked(async () =>
    {
        aria2 = await restart();
        _gidById.Clear();
        _idByGid.Clear();
        _uploadedBefore.Clear();
        _lastStatus = [];
        _slots = 0;
        await RestoreAllAsync();
    });

    private async Task RestoreAllAsync()
    {
        foreach (var r in store.ListUnfinished())
        {
            if (r.Kind == DownloadKind.Video)
            {
                // yt-dlp continues its .part files; a job cut off mid-join simply joins again.
                if (r.Status != DownloadStatus.Paused && !_videos.ContainsKey(r.Id)) store.Update(r with { Status = DownloadStatus.Queued });
                continue;
            }
            if (_gidById.ContainsKey(r.Id)) continue;
            if (r is { Kind: DownloadKind.Torrent, Status: DownloadStatus.Seeding } && SeedPlan.OptionsFor(settings().SeedRatio, r.UploadedBytes, r.TotalBytes ?? 0) == null)
            {
                // Ratio already paid; re-adding would need seed-ratio 0.0, which aria2 reads as "seed forever".
                store.Update(r with { Status = DownloadStatus.Finished, FinishedAt = r.FinishedAt ?? time.GetUtcNow() });
                continue;
            }
            if (CantReachFolder(r))
            {
                // Not handed to aria2: Resume adds it again once the drive is back. One Chris paused himself needs no news.
                if (r.Status != DownloadStatus.Paused) Hold(r);
                continue;
            }
            try { await ReAddAsync(Released(r), pause: r.Status == DownloadStatus.Paused); }
            catch (Exception e) when (e is Aria2Exception or IOException)
            {
                // aria2 refused this one job: show it as failed, keep restoring the rest.
                store.Update(r with { Status = DownloadStatus.Failed, Error = "Couldn't restart: " + e.Message });
            }
        }
        PumpVideos();
    }

    /// <summary>
    /// A new catch of a URL we already have a partial file for: take the fresh cookies and continue the same file.
    /// Returns null when nothing matches. A private catch (<paramref name="isPrivate"/>) only ever matches a private row.
    /// </summary>
    public Task<DownloadRecord?> ResumeFromCatchAsync(string url, string? finalUrl, RequestHeaders headers, bool isPrivate = false) => Locked<DownloadRecord?>(async () =>
    {
        var r = store.FindResumable(url, isPrivate) ?? (finalUrl != null ? store.FindResumable(finalUrl, isPrivate) : null);
        if (r == null) return null;
        if (_gidById.Remove(r.Id, out var gid))
        {
            _idByGid.Remove(gid);
            try { await aria2.RemoveAsync(gid); } catch (Aria2Exception) { }
            await WaitStoppedAsync(gid);
            await TryRemoveResultAsync(gid);
        }
        // The cookies were read for this catch's URL, so that is the one aria2 gets.
        r = r with { FinalUrl = finalUrl ?? url, Headers = headers, Status = DownloadStatus.Queued, Error = null };
        return CantReachFolder(r) ? Hold(r) : await ReAddAsync(r, pause: false);
    });

    /// <summary>The record's current aria2 gid, if aria2 has it (for the details log).</summary>
    public string? GidOf(long id)
    {
        // shortcut: unlocked read from the UI thread (writes happen under _gate); a clash with a write can throw
        // anything from a torn Dictionary, which just skips one log refresh. Take a real lock if it ever matters more.
        try { return _gidById.TryGetValue(id, out var gid) ? gid : null; }
        catch (Exception) { return null; }
    }

    public IReadOnlyList<string> Notes(long id)
    {
        lock (_notes) return _notes.TryGetValue(id, out var l) ? [.. l] : [];
    }

    private void Note(long id, string text)
    {
        lock (_notes)
        {
            if (!_notes.TryGetValue(id, out var l)) _notes[id] = l = [];
            l.Add(text);
            if (l.Count > 50) l.RemoveAt(0);
        }
    }

    /// <summary>A private one whose folder can't be made is stored Paused in that folder (see <see cref="Hold"/>).</summary>
    public Task<DownloadRecord> AddAsync(NewDownload d, bool start) => Locked(async () =>
    {
        if (!d.IsPrivate) Directory.CreateDirectory(d.Dir);
        var reserved = Reserved();
        var rec = new DownloadRecord
        {
            Kind = DownloadKind.File,
            Url = d.Url,
            FinalUrl = d.FinalUrl,
            PageUrl = d.PageUrl,
            FileName = FileNames.Unique(d.Dir, FileNames.Sanitize(d.FileName), reserved),
            Dir = d.Dir,
            Category = d.Category,
            Status = start ? DownloadStatus.Queued : DownloadStatus.Paused,
            IsPrivate = d.IsPrivate,
            CreatedAt = time.GetUtcNow(),
            Headers = d.Headers,
            KeepName = d.KeepName,
        };
        rec = rec with { Id = store.Insert(rec) };
        if (CantReachFolder(rec)) return Hold(rec, neverSent: true);
        try { await SendToAria2Async(rec, pause: !start); }
        catch (Aria2Exception)
        {
            store.Delete(rec.Id); // never a row aria2 doesn't know: the caller's retry would add another
            throw;
        }
        return rec;
    });

    /// <summary>
    /// A magnet: aria2 fetches the metadata into the torrents folder (status GettingInfo), then the poll moves it to
    /// PickingFiles and raises <see cref="FilesNeeded"/>. A torrent already in the list is returned as AlreadyThere.
    /// </summary>
    public async Task<AddTorrentResult> AddMagnetAsync(string magnet, bool isPrivate = false)
    {
        var (hash, name) = Magnet.Parse(magnet) ?? throw new NotATorrentException("Not a magnet link");
        return await Locked(async () =>
        {
            if (store.FindByInfoHash(hash) is { } existing) return new AddTorrentResult(existing, true);
            var rec = new DownloadRecord
            {
                Kind = DownloadKind.Torrent,
                Url = magnet,
                FileName = FileNames.Sanitize(name ?? hash),
                Dir = settings().FolderFor(Category.Torrents),
                Category = Category.Torrents,
                Status = DownloadStatus.GettingInfo,
                IsPrivate = isPrivate,
                CreatedAt = time.GetUtcNow(),
                InfoHash = hash,
            };
            rec = rec with { Id = store.Insert(rec) };
            try { await SendMetadataJobAsync(rec); }
            catch (Aria2Exception)
            {
                store.Delete(rec.Id);
                throw;
            }
            return new AddTorrentResult(rec, false);
        });
    }

    /// <summary>
    /// A .torrent file's bytes: added paused (status PickingFiles) and <see cref="FilesNeeded"/> raised.
    /// Throws <see cref="NotATorrentException"/> for anything over 16 MB or that isn't a bencoded dictionary.
    /// </summary>
    public async Task<AddTorrentResult> AddTorrentFileAsync(byte[] torrent, bool isPrivate = false)
    {
        if (torrent.Length is 0 or > MaxTorrentBytes || torrent[0] != (byte)'d') throw new NotATorrentException();
        return await Locked(async () =>
        {
            var dir = settings().FolderFor(Category.Torrents);
            string gid;
            try { gid = await aria2.AddTorrentAsync(torrent, PausedIn(dir)); }
            catch (Aria2Exception e)
            {
                // aria2 already runs this torrent (e.g. its magnet is getting info): show that row.
                var held = Regex.Match(e.Message, "InfoHash ([0-9a-fA-F]{40}) is already registered");
                if (held.Success && store.FindByInfoHash(held.Groups[1].Value) is { } running) return new AddTorrentResult(running, true);
                throw new NotATorrentException(inner: e);
            }
            var s = await aria2.TellStatusAsync(gid);
            var existing = s.InfoHash == null ? null : store.FindByInfoHash(s.InfoHash);
            if (s.InfoHash is not { Length: 40 } || existing != null)
            {
                await RemoveJobAsync(gid);
                return existing != null ? new AddTorrentResult(existing, true) : throw new NotATorrentException();
            }
            var hash = s.InfoHash.ToLowerInvariant();
            Directory.CreateDirectory(TorrentsDir);
            var file = Path.Combine(TorrentsDir, hash + ".torrent");
            await File.WriteAllBytesAsync(file, torrent);
            var rec = new DownloadRecord
            {
                Kind = DownloadKind.Torrent,
                Url = "magnet:?xt=urn:btih:" + hash,
                FileName = hash, // aria2's own name once its file list is read
                Dir = dir,
                Category = Category.Torrents,
                Status = DownloadStatus.PickingFiles,
                IsPrivate = isPrivate,
                CreatedAt = time.GetUtcNow(),
                InfoHash = hash,
                TorrentFile = file,
            };
            rec = rec with { Id = store.Insert(rec) };
            return new AddTorrentResult(await PickingFilesAsync(rec, gid), false);
        });
    }

    /// <summary>
    /// The picker's Start (or Later, with start false): the chosen files go to <paramref name="dir"/>, or to
    /// "dir\Name (2)" when "dir\Name" already exists, so nothing old is touched. <paramref name="isPrivate"/> true makes the row private.
    /// </summary>
    public Task StartTorrentAsync(long id, IReadOnlyList<int> selected, string dir, bool start, bool isPrivate = false) => Locked(async () =>
    {
        if (selected.Count == 0) throw new ArgumentException("No files selected", nameof(selected));
        if (store.Get(id) is not { Status: DownloadStatus.PickingFiles } r || !_gidById.TryGetValue(id, out var gid)) return;
        var jobDir = JobDir(id, dir, r.FileName);
        var picked = selected.Distinct().Order().ToList();
        var total = (await aria2.GetFilesAsync(gid)).Where(f => picked.Contains(f.Index)).Sum(f => f.Length);
        // aria2's changeOption takes select-file but keeps a torrent's file paths under the old dir, so the
        // paused job is swapped for one added with the right dir (nothing was written by the paused one).
        _gidById.Remove(id);
        _idByGid.Remove(gid);
        await RemoveJobAsync(gid);
        r = r with
        {
            Dir = jobDir, SelectedFiles = string.Join(",", picked), TotalBytes = total,
            Status = start ? DownloadStatus.Queued : DownloadStatus.Paused,
            IsPrivate = r.IsPrivate || isPrivate,
        };
        store.Update(r);
        if (isPrivate) store.TruncateWal(); // older WAL frames still hold the public name
        if (CantReachFolder(r, dir))
        {
            // Its paused job is gone already: Resume adds it again, in a job folder picked once the folder is there.
            Hold(r with { Dir = dir }, neverSent: true);
            return;
        }
        try { await SendTorrentAsync(r, pause: !start); }
        catch (Exception e) when (e is Aria2Exception or IOException) { store.Update(r with { Status = DownloadStatus.Failed, Error = e.Message }); }
    });

    /// <summary>The picker's Cancel: the paused job, the record and the saved .torrent go; nothing was written.</summary>
    public Task CancelTorrentAsync(long id) => DeleteAsync(id, deleteFiles: false);

    /// <summary>A torrent still waiting in PickingFiles: read its files again and raise <see cref="FilesNeeded"/>.</summary>
    public Task ReopenPickerAsync(long id) => Locked(async () =>
    {
        if (store.Get(id) is not { Status: DownloadStatus.PickingFiles } || !_gidById.TryGetValue(id, out var gid)) return;
        _filesNeeded.Add((id, await aria2.GetFilesAsync(gid)));
    });

    /// <summary>A waiting torrent's files (the picker's list), or null when it isn't waiting in PickingFiles.</summary>
    public Task<IReadOnlyList<Aria2File>?> PickingFilesOfAsync(long id) => Locked<IReadOnlyList<Aria2File>?>(async () =>
        store.Get(id) is { Status: DownloadStatus.PickingFiles } && _gidById.TryGetValue(id, out var gid) ? await aria2.GetFilesAsync(gid) : null);

    /// <summary>Every record as stored now (newer than <see cref="Current"/> until the next poll).</summary>
    public Task<IReadOnlyList<DownloadRecord>> RecordsAsync() => Locked(() => Task.FromResult(store.ListAll()));

    private static Dictionary<string, object> PausedIn(string dir) => new() { ["pause"] = "true", ["dir"] = dir };

    // aria2 reads seed-ratio 0.0 as "seed forever", so a paid-up torrent stops when finished instead.
    private Dictionary<string, string> SeedOptions(long uploaded, long size) =>
        new(SeedPlan.OptionsFor(settings().SeedRatio, uploaded, size) ?? new Dictionary<string, string> { ["seed-time"] = "0" });

    /// <summary>Maps the paused job to the record, marks it PickingFiles and queues the picker. Inside the gate.</summary>
    private async Task<DownloadRecord> PickingFilesAsync(DownloadRecord r, string gid)
    {
        Map(r.Id, gid, 0);
        var files = await aria2.GetFilesAsync(gid);
        r = r with
        {
            Status = DownloadStatus.PickingFiles, TotalBytes = files.Sum(f => f.Length), Error = null,
            FileName = AriaName(r.Dir, files) ?? r.FileName,
        };
        store.Update(r);
        _filesNeeded.Add((r.Id, files));
        return r;
    }

    /// <summary>
    /// The torrent's top folder (or single file) as aria2 writes it under <paramref name="dir"/>: aria2 percent-encodes
    /// characters Windows forbids ("Show: S01?" becomes "Show%3A S01%3F"), so the name comes from its own paths.
    /// </summary>
    private static string? AriaName(string dir, IReadOnlyList<Aria2File> files)
    {
        if (files.FirstOrDefault()?.Path is not { Length: > 0 } path) return null;
        var rel = Path.GetRelativePath(dir, Path.GetFullPath(path));
        var first = rel.Split(Path.DirectorySeparatorChar)[0];
        return Path.IsPathRooted(rel) || first is "" or "." or ".." ? null : first;
    }

    /// <summary>A magnet's metadata is in: its own record becomes the torrent (no duplicate check, it would find itself).</summary>
    private async Task MetadataDoneAsync(DownloadRecord r)
    {
        var file = Path.Combine(TorrentsDir, r.InfoHash + ".torrent");
        var dir = settings().FolderFor(Category.Torrents);
        var gid = await aria2.AddTorrentAsync(await File.ReadAllBytesAsync(file), PausedIn(dir));
        var s = await aria2.TellStatusAsync(gid);
        r = r with
        {
            InfoHash = s.InfoHash?.ToLowerInvariant() ?? r.InfoHash, TorrentFile = file, Dir = dir,
        };
        await PickingFilesAsync(r, gid);
    }

    private async Task SendMetadataJobAsync(DownloadRecord r)
    {
        Directory.CreateDirectory(TorrentsDir);
        File.Delete(Path.Combine(TorrentsDir, r.InfoHash + ".torrent")); // a stale copy would stop aria2 saving the new one
        var gid = await aria2.AddUriAsync([r.Url], new Dictionary<string, object>
        {
            ["bt-metadata-only"] = "true",
            ["bt-save-metadata"] = "true",
            ["dir"] = TorrentsDir,
        });
        store.Update(r with { Status = DownloadStatus.GettingInfo, Error = null });
        Map(r.Id, gid, 0);
    }

    /// <summary>Re-adds a torrent after a restart or a failure, with its files, folder and the ratio still owed.</summary>
    private async Task SendTorrentAsync(DownloadRecord r, bool pause)
    {
        if (r.TorrentFile == null)
        {
            await SendMetadataJobAsync(r);
            return;
        }
        var bytes = await ReadTorrentAsync(r.TorrentFile);
        if (r.Status == DownloadStatus.PickingFiles)
        {
            // Only re-added: the picker reopens when Chris double-clicks the row.
            Map(r.Id, await aria2.AddTorrentAsync(bytes, PausedIn(r.Dir)), 0);
            return;
        }
        // aria2 reloads the upload total from its control file and counts it towards the ratio itself; only
        // without one does it start from 0 and need the ratio still owed.
        var before = File.Exists(r.FullPath + ".aria2") ? 0 : r.UploadedBytes;
        var o = new Dictionary<string, object> { ["dir"] = r.Dir, ["pause"] = pause ? "true" : "false" };
        if (r.SelectedFiles != null) o["select-file"] = r.SelectedFiles;
        foreach (var (k, v) in SeedOptions(before, r.TotalBytes ?? 0)) o[k] = v;
        // Done files whose control file is gone would be refused as "already exists"; seed them as they are.
        if (r.Status == DownloadStatus.Seeding || r.TotalBytes > 0 && r.DoneBytes >= r.TotalBytes) o["bt-seed-unverified"] = "true";
        Map(r.Id, await aria2.AddTorrentAsync(bytes, o), before);
    }

    private static Task<byte[]> ReadTorrentAsync(string file) => File.Exists(file)
        ? File.ReadAllBytesAsync(file)
        : throw new FileNotFoundException("The saved .torrent file is gone. Remove this one and add the torrent again.");

    private void Map(long id, string gid, long uploadedBefore)
    {
        _gidById[id] = gid;
        _idByGid[gid] = id;
        _uploadedBefore[gid] = uploadedBefore;
    }

    private async Task RemoveJobAsync(string gid)
    {
        try { await aria2.RemoveAsync(gid); } catch (Aria2Exception) { }
        await WaitStoppedAsync(gid);
        await TryRemoveResultAsync(gid);
    }

    /// <summary>Catch box default: the page title, else the page URL's last part, else "video"; always .mp4.</summary>
    public static string DefaultVideoName(VideoRequest r)
    {
        var stem = string.IsNullOrWhiteSpace(r.Title) ? null : FileNames.Sanitize(r.Title);
        if (stem is { Length: > 150 })
        {
            var cut = char.IsLowSurrogate(stem[150]) ? 149 : 150; // don't split a surrogate pair
            stem = stem[..cut].TrimEnd(' ', '.');
        }
        if (string.IsNullOrEmpty(stem))
        {
            var fromUrl = FileNames.FromUrl(r.PageUrl);
            stem = fromUrl == "download" ? "video" : Path.GetFileNameWithoutExtension(fromUrl);
        }
        return (string.IsNullOrEmpty(stem) ? "video" : stem) + ".mp4";
    }

    public Task<DownloadRecord> AddVideoAsync(VideoRequest r, string fileName, string dir, int? height, bool start, bool isPrivate = false) => Locked(() =>
    {
        if (!isPrivate) Directory.CreateDirectory(dir);
        var name = FileNames.Sanitize(fileName);
        if (!name.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)) name += ".mp4";
        var rec = new DownloadRecord
        {
            Kind = DownloadKind.Video,
            Url = r.PageUrl.AbsoluteUri,
            PageUrl = r.PageUrl.AbsoluteUri,
            FileName = FileNames.Unique(dir, name, Reserved()),
            Dir = dir,
            Category = Category.Video,
            Status = start ? DownloadStatus.Queued : DownloadStatus.Paused,
            IsPrivate = isPrivate,
            CreatedAt = time.GetUtcNow(),
            Headers = new RequestHeaders(null, null, r.UserAgent, r.Cookies),
            Streams = r.Streams,
            QualityHeight = height,
        };
        rec = rec with { Id = store.Insert(rec) };
        if (CantReachFolder(rec)) Hold(rec, neverSent: true);
        PumpVideos();
        return Task.FromResult(store.Get(rec.Id)!);
    });

    /// <summary>App exit: stop every yt-dlp run; the records stay unfinished and restart next time.</summary>
    public Task StopVideosAsync() => Locked(async () =>
    {
        _stopping = true; // a poll already waiting on the gate must not start new runs after this
        foreach (var id in _videos.Keys.ToList()) await StopVideoAsync(id);
    });

    // Names of downloads that haven't written their file yet are taken too, so two quick adds never collide.
    // A torrent's job folder ("dir\Name (2)") is taken too, not only "dir\Name (2)\Name" inside it.
    private HashSet<string> Reserved(long exceptId = 0) => store.ListAll()
        .Where(r => r.Status != DownloadStatus.Finished && r.Id != exceptId)
        .SelectMany(r => r.Kind == DownloadKind.Torrent ? [r.FullPath, r.Dir] : new[] { r.FullPath })
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Starts queued video jobs, oldest first, up to MaxConcurrent at once. Inside the gate.</summary>
    private void PumpVideos()
    {
        if (_stopping) return;
        foreach (var r in store.ListUnfinished().Where(r => r.Kind == DownloadKind.Video && r.Status == DownloadStatus.Queued))
        {
            if (_videos.Count >= Math.Max(1, settings().MaxConcurrent)) return;
            if (_videos.ContainsKey(r.Id)) continue;
            if (CantReachFolder(r))
            {
                Hold(r);
                continue;
            }
            if (video == null || r.PageUrl == null)
            {
                store.Update(r with { Status = DownloadStatus.Failed, Error = VideoJobRunner.NotFound });
                continue;
            }
            var job = new VideoJob();
            _videos[r.Id] = job;
            store.Update(r with { Status = DownloadStatus.Downloading, Error = null });
            var req = new VideoRequest(new Uri(r.PageUrl), null, r.Streams ?? [], r.Headers?.CookieList ?? [], r.Headers?.UserAgent, r.IsPrivate);
            var id = r.Id;
            job.Run = Task.Run(() => video.RunAsync(req, r.Dir, Path.GetFileNameWithoutExtension(r.FileName), r.QualityHeight,
                t => OnVideoProgress(id, job, t), job.Cts.Token));
            _ = job.Run.ContinueWith(t => Locked(() => OnVideoEndedAsync(id, job, t)), TaskScheduler.Default);
        }
    }

    private void OnVideoProgress(long id, VideoJob job, VideoProgressTracker t)
    {
        job.Done = t.DoneBytes;
        job.Total = t.TotalBytes;
        job.Speed = t.SpeedBps;
        if (!t.Joining || job.Joining) return;
        job.Joining = true;
        // Shown at once, not at the next poll: the join step is short and the UI should name it.
        if (!job.Cts.IsCancellationRequested && store.Get(id) is { Status: DownloadStatus.Downloading } r)
            store.Update(r with { Status = DownloadStatus.Joining });
    }

    private async Task OnVideoEndedAsync(long id, VideoJob job, Task<VideoResult> run)
    {
        // Pause and Delete take the job out themselves (and apply its result); then the record is theirs.
        if (!_videos.TryGetValue(id, out var current) || current != job) return;
        _videos.Remove(id);
        job.Cts.Dispose();
        try { await ApplyVideoResultAsync(id, run); }
        catch (Exception e)
        {
            // Nobody awaits this handler: an error here would leave the job showing "Downloading" forever.
            if (store.Get(id) is { } r) store.Update(r with { Status = DownloadStatus.Failed, Error = e.Message });
        }
        PumpVideos();
    }

    private async Task ApplyVideoResultAsync(long id, Task<VideoResult> run)
    {
        var r = store.Get(id);
        if (r != null)
        {
            var result = run.IsFaulted ? new VideoResult.Failed(run.Exception!.GetBaseException().Message) : run.Result;
            switch (result)
            {
                case VideoResult.Done d:
                    var size = new FileInfo(d.Path).Length;
                    store.Update(r with
                    {
                        Status = DownloadStatus.Finished, FileName = Path.GetFileName(d.Path), DoneBytes = size, TotalBytes = size,
                        FinishedAt = time.GetUtcNow(), Error = null, Headers = null,
                    });
                    break;
                case VideoResult.Failed f:
                    store.Update(r with { Status = DownloadStatus.Failed, Error = f.Message });
                    break;
                case VideoResult.FallbackToFile ff:
                    await FallbackToFileAsync(r, ff);
                    break;
            }
        }
    }

    /// <summary>yt-dlp didn't know the site and the page only had a direct media file: an ordinary aria2 job.</summary>
    private async Task FallbackToFileAsync(DownloadRecord r, VideoResult.FallbackToFile ff)
    {
        var ext = Path.GetExtension(ff.Url.AbsolutePath);
        if (ext.Length is < 2 or > 6) ext = ".mp4";
        var name = FileNames.Unique(r.Dir, FileNames.Sanitize(Path.GetFileNameWithoutExtension(r.FileName) + ext), Reserved(r.Id));
        var f = r with
        {
            Kind = DownloadKind.File, Url = ff.Url.AbsoluteUri, FinalUrl = null, FileName = name, Status = DownloadStatus.Queued, Error = null,
            Headers = new RequestHeaders(CookieHeader(r.Headers?.CookieList, ff.Url), ff.Referer.AbsoluteUri, r.Headers?.UserAgent),
        };
        store.Update(f);
        try { await SendToAria2Async(f, pause: false); }
        catch (Aria2Exception e) { store.Update(f with { Status = DownloadStatus.Failed, Error = e.Message }); }
    }

    /// <summary>The browser cookies that would go to <paramref name="url"/>'s host, as a Cookie header (never to other hosts).</summary>
    public static string? CookieHeader(IReadOnlyList<BrowserCookie>? cookies, Uri url)
    {
        if (cookies == null) return null;
        var host = url.IdnHost;
        var picked = cookies.Where(c =>
        {
            var d = c.Domain.TrimStart('.');
            var hostMatch = c.HostOnly
                ? string.Equals(host, d, StringComparison.OrdinalIgnoreCase)
                : string.Equals(host, d, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + d, StringComparison.OrdinalIgnoreCase);
            return hostMatch && (!c.Secure || url.Scheme == Uri.UriSchemeHttps) && url.AbsolutePath.StartsWith(c.Path, StringComparison.Ordinal);
        }).Select(c => c.Name + "=" + c.Value).ToList();
        return picked.Count == 0 ? null : string.Join("; ", picked);
    }

    /// <summary>Kills a running yt-dlp job and waits until the process is gone. Inside the gate.</summary>
    private async Task StopVideoAsync(long id)
    {
        if (!_videos.Remove(id, out var job)) return;
        job.Cts.Cancel();
        try { await job.Run; } catch (Exception) { } // a faulted run is stopped too
        job.Cts.Dispose();
        // It may have finished just before the kill: a Done must not be lost (its end handler now skips it).
        if (!job.Run.IsCompletedSuccessfully || job.Run.Result is not VideoResult.Canceled) await ApplyVideoResultAsync(id, job.Run);
    }

    public Task PauseAsync(long id) => Locked(async () =>
    {
        await StopVideoAsync(id);
        if (_gidById.TryGetValue(id, out var gid))
        {
            try { await aria2.PauseAsync(gid); }
            catch (Aria2Exception) { } // already stopped or paused
        }
        if (store.Get(id) is { Status: DownloadStatus.Queued or DownloadStatus.Downloading or DownloadStatus.Joining or DownloadStatus.Seeding } r)
            store.Update(r with { Status = DownloadStatus.Paused });
        PumpVideos();
    });

    public Task ResumeAsync(long id) => Locked(async () =>
    {
        var r = store.Get(id);
        if (r == null || r.Status is DownloadStatus.Finished or DownloadStatus.PickingFiles) return;
        if (CantReachFolder(r))
        {
            Hold(r);
            return;
        }
        r = Released(r);
        if (r is { Kind: DownloadKind.Torrent, TorrentFile: { } file, SelectedFiles: null })
        {
            // Failed before its files were picked: back to the picker, never every file into the folder unasked.
            if (_gidById.Remove(id, out var old))
            {
                _idByGid.Remove(old);
                await RemoveJobAsync(old);
            }
            try { await PickingFilesAsync(r, await aria2.AddTorrentAsync(await ReadTorrentAsync(file), PausedIn(r.Dir))); }
            catch (Exception e) when (e is Aria2Exception or IOException) { store.Update(r with { Status = DownloadStatus.Failed, Error = e.Message }); }
            return;
        }
        // A magnet still fetching its metadata stays "Getting info": the poll turns it into the picker.
        r = r with { Status = r is { Kind: DownloadKind.Torrent, TorrentFile: null } ? DownloadStatus.GettingInfo : DownloadStatus.Queued, Error = null };
        if (r.Kind == DownloadKind.Video)
        {
            if (_videos.ContainsKey(id)) return;
            store.Update(r);
            PumpVideos();
        }
        else if (_gidById.TryGetValue(id, out var gid))
        {
            store.Update(r);
            try { await aria2.UnpauseAsync(gid); }
            catch (Aria2Exception) { }
        }
        else
        {
            // Failed/Expired jobs are gone from aria2: add again; aria2 continues from the .aria2 control file.
            try { await ReAddAsync(r, pause: false); }
            catch (Exception e) when (e is Aria2Exception or IOException) { store.Update(r with { Status = DownloadStatus.Failed, Error = e.Message }); }
        }
    });

    /// <summary>Removes the record and its job; returns the paths that couldn't be deleted (held open by another program).</summary>
    public Task<IReadOnlyList<string>> DeleteAsync(long id, bool deleteFiles) => Locked<IReadOnlyList<string>>(async () =>
    {
        var left = new List<string>();
        async Task Delete(Func<Task> delete, string path)
        {
            try { await delete(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { left.Add(path); }
        }
        var r = store.Get(id);
        await StopEngineSideAsync(id);
        store.Delete(id);
        // Held before it ever ran: nothing on the drive is its own (its name was picked without seeing the drive).
        if (r?.Error == NeverSent) deleteFiles = false;
        // Finished rows don't hold their name: a newer row may have taken it since. Its files are that row's now.
        var others = store.ListAll().SelectMany(o => o.Kind == DownloadKind.Torrent ? [o.FullPath, o.Dir] : new[] { o.FullPath }).ToList();
        var taken = r != null && others.Any(p => string.Equals(p, r.FullPath, StringComparison.OrdinalIgnoreCase)
            || p.StartsWith(r.FullPath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
        if (taken) deleteFiles = false;
        if (r is { Kind: DownloadKind.Video } && r.Error != NeverSent)
        {
            // Parts without their record are useless, and a later job with the same name would take them as its own.
            // A finished one has none left: a work folder of its name belongs to a newer job.
            var work = VideoJobRunner.WorkDir(r.Dir, Path.GetFileNameWithoutExtension(r.FileName));
            if (r.Status != DownloadStatus.Finished && !taken) await Delete(() => DeleteDirWithRetryAsync(work), work);
            if (deleteFiles && r.Status == DownloadStatus.Finished) await Delete(() => DeleteWithRetryAsync(r.FullPath), r.FullPath);
        }
        // A torrent not started yet has no files of its own; its name may be someone else's folder.
        else if (deleteFiles && r != null && (r.Kind != DownloadKind.Torrent || r.SelectedFiles != null))
        {
            await Delete(() => DeleteWithRetryAsync(r.FullPath, folder: r.Kind == DownloadKind.Torrent), r.FullPath);
            await Delete(() => DeleteWithRetryAsync(r.FullPath + ".aria2"), r.FullPath + ".aria2");
        }
        if (r?.TorrentFile is { } torrent) await Delete(() => DeleteWithRetryAsync(torrent), torrent);
        PumpVideos();
        return left;
    });

    /// <summary>Stops the record's yt-dlp run and removes its aria2 job; the record and every file stay. Inside the gate.</summary>
    private async Task StopEngineSideAsync(long id)
    {
        await StopVideoAsync(id);
        if (_gidById.Remove(id, out var gid))
        {
            _idByGid.Remove(gid);
            try { await aria2.RemoveAsync(gid); } catch (Aria2Exception) { }
            await WaitStoppedAsync(gid);
            await TryRemoveResultAsync(gid);
        }
    }

    /// <summary>
    /// Reset PIN: stops every private job, deletes their saved .torrent files and rows. Downloaded files, partial files
    /// and yt-dlp work folders stay where they are.
    /// </summary>
    public Task ForgetPrivateAsync() => Locked(async () =>
    {
        foreach (var r in store.ListAll().Where(r => r.IsPrivate))
        {
            await StopEngineSideAsync(r.Id);
            if (r.TorrentFile is { } torrent)
            {
                try { await DeleteWithRetryAsync(torrent); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // a held .torrent must not block the reset
            }
        }
        store.DeletePrivate();
        PumpVideos();
    });

    /// <summary>
    /// Moves a stopped download's data into <paramref name="privateFolder"/> and seals its record. Allowed for Finished,
    /// Paused, Queued, Failed and Expired; an unfinished one is handed back to aria2 paused, so it still resumes.
    /// </summary>
    public Task MarkPrivateAsync(long id, string privateFolder) => Locked(async () =>
    {
        if (store.Get(id) is not { } r || r.IsPrivate) return;
        if (r.Status is not (DownloadStatus.Finished or DownloadStatus.Paused or DownloadStatus.Queued or DownloadStatus.Failed or DownloadStatus.Expired)
            || _videos.ContainsKey(id))
            throw new InvalidOperationException("Pause the download before marking it private");
        // Before anything is stopped: with the folder out of reach the row stays exactly as it was.
        try { Directory.CreateDirectory(privateFolder); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new PrivateFolderMissingException(e);
        }
        if (_gidById.Remove(id, out var gid))
        {
            _idByGid.Remove(gid);
            try { await aria2.RemoveAsync(gid); } catch (Aria2Exception) { }
            await WaitStoppedAsync(gid);
            // A queued job may have run, or even finished, since the last poll.
            try
            {
                var s = await aria2.TellStatusAsync(gid);
                r = r.Kind == DownloadKind.Torrent ? ApplyTorrent(r, s, time.GetUtcNow()) : Apply(r, s, time.GetUtcNow());
            }
            catch (Aria2Exception) { }
            await TryRemoveResultAsync(gid);
        }
        var finished = r.Status == DownloadStatus.Finished;
        // A torrent whose files were never picked has nothing of its own on disk (its name may be someone else's folder).
        var unpicked = r.Kind == DownloadKind.Torrent && r.SelectedFiles == null;
        var name = FileNames.Unique(privateFolder, r.FileName, Reserved(id));
        var target = r with { IsPrivate = true, Dir = privateFolder, FileName = name };
        var moves = new List<(string From, string To, bool Folder)>();
        if (unpicked) target = r with { IsPrivate = true, Dir = privateFolder };
        else if (r.Kind == DownloadKind.Torrent)
        {
            // aria2 names the torrent's folder itself, so a taken name gets a job folder of its own (as StartTorrentAsync does).
            target = r with { IsPrivate = true, Dir = name == r.FileName ? privateFolder : Path.Combine(privateFolder, name) };
            moves.Add((r.FullPath, target.FullPath, true));
            moves.Add((r.FullPath + ".aria2", target.FullPath + ".aria2", false));
        }
        else
        {
            moves.Add((r.FullPath, target.FullPath, false));
            moves.Add(r.Kind == DownloadKind.Video
                ? (VideoJobRunner.WorkDir(r.Dir, Path.GetFileNameWithoutExtension(r.FileName)), VideoJobRunner.WorkDir(privateFolder, Path.GetFileNameWithoutExtension(name)), true)
                : (r.FullPath + ".aria2", target.FullPath + ".aria2", false));
        }
        Exception? failed = null;
        // Off the UI thread: a cross-drive move copies whole files (still inside the gate, so nothing else touches the job).
        try { await Task.Run(() => MoveAll(moves)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            failed = e;
            target = r; // MoveAll put everything back: the record stays where the data is
        }
        // StartTorrentAsync's "dir\Name (2)" job folder, now empty, would still show the name.
        var stem = r.FileName[..^FileNames.Extension(r.FileName).Length];
        if (failed == null && r.Kind == DownloadKind.Torrent && !unpicked && Path.GetFileName(r.Dir).StartsWith(stem + " (", StringComparison.Ordinal))
        {
            try { if (Directory.Exists(r.Dir) && !Directory.EnumerateFileSystemEntries(r.Dir).Any()) Directory.Delete(r.Dir); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        var unfinished = !finished && !unpicked;
        if (unfinished) target = target with { Status = DownloadStatus.Paused, Error = null };
        if (!unfinished || target.Kind == DownloadKind.Video) store.Update(target); // yt-dlp jobs have no aria2 job to re-add
        else
        {
            try { await ReAddAsync(target, pause: true); }
            catch (Exception e) when (e is Aria2Exception or IOException) { store.Update(target with { Status = DownloadStatus.Failed, Error = e.Message }); }
        }
        if (target.IsPrivate) store.TruncateWal(); // older WAL frames still hold the public url and name
        // The message is shown as is: no names or paths in it.
        if (failed != null) throw new IOException("Couldn't move the files to the private folder", failed);
    });

    /// <summary>Moves each existing entry in order, never over anything; on a failure the ones already moved go back.</summary>
    private static void MoveAll(IEnumerable<(string From, string To, bool Folder)> moves)
    {
        var done = new Stack<(string From, string To, bool Folder)>();
        try
        {
            foreach (var m in moves)
                if (MoveEntry(m.From, m.To, m.Folder)) done.Push(m);
        }
        catch
        {
            foreach (var m in done) MoveEntry(m.To, m.From, m.Folder);
            throw;
        }
    }

    private static bool MoveEntry(string from, string to, bool folder)
    {
        if (folder && Directory.Exists(from))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            // Directory.Move is a rename and can't cross drives (File.Move copies by itself).
            if (string.Equals(Path.GetPathRoot(Path.GetFullPath(from)), Path.GetPathRoot(Path.GetFullPath(to)), StringComparison.OrdinalIgnoreCase))
                Directory.Move(from, to);
            else CopyThenDelete(from, to);
            return true;
        }
        if (!File.Exists(from)) return false;
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        File.Move(from, to);
        return true;
    }

    /// <summary>
    /// A folder move by copying: the source goes only once the whole copy is there; a failed copy is removed again and
    /// the source left as it was. Never writes over anything.
    /// </summary>
    internal static void CopyThenDelete(string from, string to)
    {
        if (Directory.Exists(to) || File.Exists(to)) throw new IOException("The destination is taken");
        try
        {
            Directory.CreateDirectory(to);
            foreach (var d in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories))
                Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, d)));
            foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
                File.Copy(f, Path.Combine(to, Path.GetRelativePath(from, f)));
        }
        catch
        {
            try { Directory.Delete(to, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            throw;
        }
        // The data is safe at the destination now; a source file held open by another program just stays behind.
        try { Directory.Delete(from, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public Task PollOnceAsync() => Locked(async () =>
    {
        var all = await aria2.TellAllAsync();
        var now = time.GetUtcNow();
        foreach (var s in all)
        {
            if (!_idByGid.TryGetValue(s.Gid, out var id))
            {
                // Leftover result of a job we removed or no longer track.
                if (s.Status is "complete" or "error" or "removed")
                    await TryRemoveResultAsync(s.Gid);
                continue;
            }
            var r = store.Get(id);
            if (r == null) continue;
            var updated = r.Kind == DownloadKind.Torrent ? ApplyTorrent(r, s, now) : Apply(r, s, now);
            if (s.Status is "complete" or "error")
            {
                _idByGid.Remove(s.Gid);
                _gidById.Remove(id);
                await TryRemoveResultAsync(s.Gid);
                if (r is { Kind: DownloadKind.Torrent, TorrentFile: null } && s.Status == "complete")
                {
                    try { await MetadataDoneAsync(r); }
                    catch (Exception e) when (e is Aria2Exception or IOException)
                    {
                        store.Update(r with { Status = DownloadStatus.Failed, Error = e.Message });
                    }
                    continue;
                }
                if (s.Status == "error" && r.Kind != DownloadKind.Torrent && updated.DoneBytes > 0 && s.ErrorCode != null && ExpiredCodes.Contains(s.ErrorCode))
                    updated = updated with { Status = DownloadStatus.Expired, Error = ExpiredMessage };
                else if (s.Status == "error" && r.Kind == DownloadKind.File && Refused(s))
                    updated = updated with { Error = RefusedMessage };
                else if (s.Status == "complete" && r.Kind == DownloadKind.File)
                    updated = await WithExtensionAsync(updated);
            }
            if (updated != r) store.Update(updated);
        }
        _lastStatus = all.ToDictionary(s => s.Gid);

        foreach (var (id, job) in _videos)
        {
            if (store.Get(id) is not { Status: DownloadStatus.Downloading or DownloadStatus.Joining } r) continue;
            var u = r with
            {
                Status = job.Joining ? DownloadStatus.Joining : DownloadStatus.Downloading,
                DoneBytes = job.Done > 0 ? job.Done : r.DoneBytes,
                TotalBytes = job.Total ?? r.TotalBytes,
            };
            if (u != r) store.Update(u);
        }
        PumpVideos();

        // A magnet getting info holds an aria2 slot (seeds don't: bt-detach-seed-only), so each gets one more.
        var slots = Math.Max(1, settings().MaxConcurrent) + store.ListUnfinished().Count(r => r.Status == DownloadStatus.GettingInfo);
        if (slots != _slots)
        {
            await aria2.ChangeGlobalOptionAsync(new Dictionary<string, string> { ["max-concurrent-downloads"] = slots.ToString(CultureInfo.InvariantCulture) });
            _slots = slots;
        }
    });

    /// <summary>401, 403 and 410: the link itself is no good (any more), trying it again won't help.</summary>
    private static bool Refused(Aria2Status s) => s.ErrorCode == "24"
        || s.ErrorCode == "22" && s.ErrorMessage is { } m && (m.Contains("status=401") || m.Contains("status=403") || m.Contains("status=410"));

    /// <summary>
    /// A finished file whose name has no extension gets the one its first bytes show, and the category that goes with it
    /// (with its folder, when it's in Other's). Never over another file; a file that can't be renamed now keeps its name.
    /// With <see cref="DownloadRecord.KeepName"/> only the category follows.
    /// </summary>
    private async Task<DownloadRecord> WithExtensionAsync(DownloadRecord r)
    {
        if (FileNames.HasExtension(r.FileName)) return r;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                if (FileTypes.FromFile(r.FullPath) is not { } ext) return r;
                var name = FileNames.Sanitize(r.FileName + ext);
                var category = r.Category == Category.Other ? Categorizer.For(name) : r.Category;
                var dir = r.Dir;
                var s = settings();
                if (!r.IsPrivate && category != r.Category && SamePath(dir, s.FolderFor(r.Category)))
                {
                    // Only a rename: copying a big file to another drive would hold up every other download.
                    var folder = s.FolderFor(category);
                    if (SamePath(Path.GetPathRoot(Path.GetFullPath(folder))!, Path.GetPathRoot(Path.GetFullPath(dir))!)) dir = folder;
                }
                Directory.CreateDirectory(dir);
                if (r.KeepName)
                {
                    // To the letter: no " (2)" either, so with the name taken over there it stays here.
                    if (SamePath(dir, r.Dir) || FileNames.Unique(dir, r.FileName, Reserved(r.Id)) != r.FileName) return r with { Category = category };
                    name = r.FileName;
                }
                else name = FileNames.Unique(dir, name, Reserved(r.Id));
                File.Move(r.FullPath, Path.Combine(dir, name));
                return r with { FileName = name, Dir = dir, Category = category };
            }
            // A virus scanner often holds a new file for a moment.
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (attempt == 5 || !File.Exists(r.FullPath)) return r;
                await Task.Delay(100);
            }
        }
    }

    private static bool SamePath(string a, string b) => string.Equals(
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    private static DownloadRecord Apply(DownloadRecord r, Aria2Status s, DateTimeOffset now) => s.Status switch
    {
        "active" => r with { Status = DownloadStatus.Downloading, DoneBytes = Done(r, s), TotalBytes = Total(r, s) },
        "waiting" => r with { Status = DownloadStatus.Queued, DoneBytes = Done(r, s), TotalBytes = Total(r, s) },
        "paused" => r with { Status = DownloadStatus.Paused, DoneBytes = Done(r, s), TotalBytes = Total(r, s) },
        "complete" => r with
        {
            Status = DownloadStatus.Finished,
            DoneBytes = Done(r, s),
            TotalBytes = Total(r, s),
            FinishedAt = now,
            Error = null,
            Headers = null,
        },
        "error" => r with
        {
            Status = DownloadStatus.Failed,
            DoneBytes = Done(r, s),
            TotalBytes = Total(r, s),
            Error = string.IsNullOrEmpty(s.ErrorMessage) ? $"aria2 error {s.ErrorCode}" : s.ErrorMessage,
        },
        _ => r,
    };

    private DownloadRecord ApplyTorrent(DownloadRecord r, Aria2Status s, DateTimeOffset now)
    {
        // The metadata job and the paused job waiting for the picker keep their own status.
        if (r.TorrentFile == null || r.Status == DownloadStatus.PickingFiles)
            return s.Status == "error" ? r with { Status = DownloadStatus.Failed, Error = Apply(r, s, now).Error } : r;
        // Max: until aria2 has reloaded its control file it reports 0 uploaded.
        var u = Apply(r, s, now) with { UploadedBytes = Math.Max(r.UploadedBytes, _uploadedBefore.GetValueOrDefault(s.Gid) + s.UploadLength) };
        return s is { Status: "active", Seeder: true } ? u with { Status = DownloadStatus.Seeding } : u;
    }

    private static long? Total(DownloadRecord r, Aria2Status s) => s.TotalLength > 0 ? s.TotalLength : r.TotalBytes;

    // Until aria2 knows the size it hasn't read the .aria2 control file either, so its 0 means "don't know yet".
    private static long Done(DownloadRecord r, Aria2Status s) => s.TotalLength > 0 ? s.CompletedLength : r.DoneBytes;

    /// <summary>
    /// A private row's folder (or <paramref name="folder"/>) is made now, hidden when Goatload makes it (a folder Chris
    /// picked keeps its look); true when it can't be (its drive is gone, the path is unusable). Public rows and torrents
    /// whose files aren't picked yet (still in the Torrents folder) never need it.
    /// </summary>
    private static bool CantReachFolder(DownloadRecord r, string? folder = null)
    {
        if (!r.IsPrivate || r is { Kind: DownloadKind.Torrent, SelectedFiles: null }) return false;
        folder ??= r.Dir;
        try
        {
            if (!Directory.Exists(folder)) PrivateVault.PrepareFolder(folder);
            return false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return true; }
    }

    /// <summary>
    /// A private download never runs anywhere else: it waits Paused in its own folder until the drive is back, and Chris
    /// is told (once per call into the manager). The note names nothing. Inside the gate.
    /// </summary>
    /// <param name="neverSent">Held before it ever ran: its name was picked while the folder was missing (see <see cref="Released"/>).</param>
    private DownloadRecord Hold(DownloadRecord r, bool neverSent = false)
    {
        r = r with { Status = DownloadStatus.Paused, Error = neverSent || r.Error == NeverSent ? NeverSent : null };
        store.Update(r);
        Note(r.Id, "the private folder can't be reached: paused until it's back");
        _folderMissing = true;
        return r;
    }

    /// <summary>
    /// The folder is there again: a row held before it ever ran picks its name (a torrent its job folder) again, so it
    /// never takes a file already in the folder, nor deletes it as a lost partial in <see cref="ReAddAsync"/>. Inside the gate.
    /// </summary>
    private DownloadRecord Released(DownloadRecord r)
    {
        if (r.Error != NeverSent) return r;
        r = r.Kind == DownloadKind.Torrent
            ? r with { Dir = JobDir(r.Id, r.Dir, r.FileName), Error = null }
            : r with { FileName = FileNames.Unique(r.Dir, r.FileName, Reserved(r.Id)), Error = null };
        store.Update(r);
        return r;
    }

    /// <summary>A torrent's files go to "dir\Name", or to "dir\Name (2)" when that is taken, so nothing old is touched.</summary>
    private string JobDir(long id, string dir, string name)
    {
        var unique = FileNames.Unique(dir, name, Reserved(id));
        return unique == name ? dir : Path.Combine(dir, unique);
    }

    /// <summary>
    /// Gives an existing record back to aria2, which continues from the file's .aria2 control file. A file at its path
    /// without one is never deleted (it may be Chris's own): a row that was running and whose file has its full size
    /// finished just before Goatload closed (aria2 drops the control file when done); any other starts over under a
    /// new name. Torrents: aria2 checks pieces itself.
    /// </summary>
    private async Task<DownloadRecord> ReAddAsync(DownloadRecord r, bool pause)
    {
        if (r.Kind != DownloadKind.Torrent && File.Exists(r.FullPath) && !File.Exists(r.FullPath + ".aria2"))
        {
            // aria2 makes the control file with the file, before any progress shows: running with progress and no
            // control file means aria2 had finished it.
            if (r is { Status: DownloadStatus.Downloading, DoneBytes: > 0, TotalBytes: > 0 } && new FileInfo(r.FullPath).Length == r.TotalBytes)
            {
                r = r with { Status = DownloadStatus.Finished, DoneBytes = r.TotalBytes.Value, FinishedAt = time.GetUtcNow(), Error = null, Headers = null };
                if (r.Kind == DownloadKind.File) r = await WithExtensionAsync(r);
                store.Update(r);
                return r;
            }
            r = r with { FileName = FileNames.Unique(r.Dir, r.FileName, Reserved(r.Id)), DoneBytes = 0 };
            Note(r.Id, "a file was already where this one goes: kept it, starting over under a new name");
        }
        store.Update(r);
        await SendToAria2Async(r, pause);
        return r;
    }

    private async Task SendToAria2Async(DownloadRecord r, bool pause)
    {
        if (r.Kind == DownloadKind.Torrent)
        {
            await SendTorrentAsync(r, pause);
            return;
        }
        var options = new Dictionary<string, object>
        {
            ["dir"] = r.Dir,
            ["out"] = r.FileName,
            ["pause"] = pause ? "true" : "false",
        };
        if (r.Headers?.Cookie is { Length: > 0 } cookie) options["header"] = new[] { "Cookie: " + cookie };
        if (r.Headers?.Referer is { Length: > 0 } referer) options["referer"] = referer;
        if (r.Headers?.UserAgent is { Length: > 0 } ua) options["user-agent"] = ua;

        // One URI only: the cookies were read for FinalUrl ?? Url, so they never go anywhere else.
        Map(r.Id, await aria2.AddUriAsync([r.FinalUrl ?? r.Url], options), 0);
    }

    private async Task TryRemoveResultAsync(string gid)
    {
        try { await aria2.RemoveDownloadResultAsync(gid); } catch (Aria2Exception) { }
    }

    private async Task WaitStoppedAsync(string gid)
    {
        // forceRemove returns before aria2 closes the file; wait (briefly) until it reports "removed".
        for (var i = 0; i < 50; i++)
        {
            try
            {
                if ((await aria2.TellStatusAsync(gid)).Status is "removed" or "complete" or "error") return;
            }
            catch (Aria2Exception) { return; }
            await Task.Delay(100);
        }
    }

    /// <param name="folder">Torrents only: the path may be the torrent's folder, deleted with its contents.</param>
    private static async Task DeleteWithRetryAsync(string path, bool folder = false)
    {
        for (var i = 0; ; i++)
        {
            try
            {
                // Only a torrent's own folder is ever deleted; a folder in a file record's place is never touched.
                if (Directory.Exists(path)) { if (folder) Directory.Delete(path, true); }
                else File.Delete(path);
                return;
            }
            catch (DirectoryNotFoundException) { return; } // its folder was never made: nothing to delete
            catch (FileNotFoundException) { return; }
            catch (IOException) when (i < 30) { await Task.Delay(100); }
            catch (UnauthorizedAccessException) when (i < 30) { await Task.Delay(100); }
        }
    }

    private static async Task DeleteDirWithRetryAsync(string dir)
    {
        // A just-killed yt-dlp or ffmpeg can hold a part file for a moment.
        for (var i = 0; Directory.Exists(dir); i++)
        {
            try { Directory.Delete(dir, true); }
            catch (IOException) when (i < 30) { await Task.Delay(100); }
            catch (UnauthorizedAccessException) when (i < 30) { await Task.Delay(100); }
        }
        var parent = Path.GetDirectoryName(dir)!;
        try { if (Directory.Exists(parent) && !Directory.EnumerateFileSystemEntries(parent).Any()) Directory.Delete(parent); }
        catch (IOException) { }
    }

    private IReadOnlyList<DownloadSnapshot> Snapshot()
    {
        // Called inside the gate, so the gid map and last statuses are consistent.
        var list = store.ListAll().Select(r =>
        {
            Aria2Status? s = _gidById.TryGetValue(r.Id, out var gid) && _lastStatus.TryGetValue(gid, out var st) ? st : null;
            if (_videos.TryGetValue(r.Id, out var job))
                return new DownloadSnapshot(r, r.Status == DownloadStatus.Downloading ? job.Speed : 0, 0, null, 0);
            var live = s != null && r.Status == DownloadStatus.Downloading;
            return new DownloadSnapshot(r, live ? s!.DownloadSpeed : 0, live ? s!.Connections : 0, s?.Bitfield, s?.NumPieces ?? 0);
        }).ToList();
        Volatile.Write(ref _current, list);
        return list;
    }

    private async Task<T> Locked<T>(Func<Task<T>> body)
    {
        T result;
        IReadOnlyList<DownloadSnapshot> snap;
        List<(long Id, IReadOnlyList<Aria2File> Files)> picks;
        bool folderMissing;
        await _gate.WaitAsync();
        try
        {
            result = await body();
            snap = Snapshot();
        }
        finally
        {
            picks = [.. _filesNeeded];
            _filesNeeded.Clear();
            folderMissing = _folderMissing;
            _folderMissing = false;
            _gate.Release();
        }
        Changed?.Invoke(snap);
        foreach (var (id, files) in picks) FilesNeeded?.Invoke(id, files);
        if (folderMissing) PrivateFolderMissing?.Invoke();
        return result;
    }

    private Task Locked(Func<Task> body) => Locked(async () => { await body(); return true; });
}
