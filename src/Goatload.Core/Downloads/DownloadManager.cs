using Goatload.Core.Aria2;
using Goatload.Core.Files;
using Goatload.Core.Store;
using Goatload.Core.Video;

namespace Goatload.Core.Downloads;

public sealed record NewDownload(
    string Url, string? FinalUrl, string? PageUrl, string FileName, string Dir, Category Category,
    RequestHeaders? Headers, bool IsPrivate = false);

public sealed record DownloadSnapshot(DownloadRecord Record, long SpeedBps, int Connections, string? Bitfield, int NumPieces);

/// <summary>
/// Owns the link between store records and aria2 jobs (files) and yt-dlp runs (videos). GIDs and runs live only
/// in memory: after a restart <see cref="RestoreAsync"/> re-adds every unfinished record from the store.
/// </summary>
public sealed class DownloadManager(DownloadStore store, IAria2 aria2, Func<Settings> settings, TimeProvider time, VideoJobRunner? video = null)
{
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
    private IReadOnlyList<DownloadSnapshot> _current = [];
    private readonly Dictionary<long, List<string>> _notes = [];

    public const string ExpiredMessage = "Link expired, click the link again";
    // aria2 error codes: 3 resource not found, 22 bad HTTP status (403 and the like), 24 authorization failed.
    private static readonly HashSet<string> ExpiredCodes = ["3", "22", "24"];

    public event Action<IReadOnlyList<DownloadSnapshot>>? Changed;

    public IReadOnlyList<DownloadSnapshot> Current => Volatile.Read(ref _current);
    public long TotalSpeedBps => Current.Sum(s => s.SpeedBps);

    /// <summary>Startup: hand every unfinished record back to aria2 (paused ones stay paused).</summary>
    public Task RestoreAsync() => Locked(async () =>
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
            try { await ReAddAsync(r, pause: r.Status == DownloadStatus.Paused); }
            catch (Aria2Exception e)
            {
                // aria2 refused this one job: show it as failed, keep restoring the rest.
                store.Update(r with { Status = DownloadStatus.Failed, Error = "Couldn't restart: " + e.Message });
            }
        }
        PumpVideos();
    });

    /// <summary>
    /// A new catch of a URL we already have a partial file for: take the fresh cookies and continue the same file.
    /// Returns null when nothing matches.
    /// </summary>
    public Task<DownloadRecord?> ResumeFromCatchAsync(string url, string? finalUrl, RequestHeaders headers) => Locked<DownloadRecord?>(async () =>
    {
        var r = store.FindResumable(url) ?? (finalUrl != null ? store.FindResumable(finalUrl) : null);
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
        return await ReAddAsync(r, pause: false);
    });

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

    public Task<DownloadRecord> AddAsync(NewDownload d, bool start) => Locked(async () =>
    {
        Directory.CreateDirectory(d.Dir);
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
        };
        rec = rec with { Id = store.Insert(rec) };
        await SendToAria2Async(rec, pause: !start);
        return rec;
    });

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
        Directory.CreateDirectory(dir);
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
    private HashSet<string> Reserved(long exceptId = 0) => store.ListAll()
        .Where(r => r.Status != DownloadStatus.Finished && r.Id != exceptId)
        .Select(r => r.FullPath)
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Starts queued video jobs, oldest first, up to MaxConcurrent at once. Inside the gate.</summary>
    private void PumpVideos()
    {
        if (_stopping) return;
        foreach (var r in store.ListUnfinished().Where(r => r.Kind == DownloadKind.Video && r.Status == DownloadStatus.Queued))
        {
            if (_videos.Count >= Math.Max(1, settings().MaxConcurrent)) return;
            if (_videos.ContainsKey(r.Id)) continue;
            if (video == null || r.PageUrl == null)
            {
                store.Update(r with { Status = DownloadStatus.Failed, Error = VideoJobRunner.NotFound });
                continue;
            }
            var job = new VideoJob();
            _videos[r.Id] = job;
            store.Update(r with { Status = DownloadStatus.Downloading, Error = null });
            var req = new VideoRequest(new Uri(r.PageUrl), null, r.Streams ?? [], r.Headers?.CookieList ?? [], r.Headers?.UserAgent);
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
        if (store.Get(id) is { Status: DownloadStatus.Queued or DownloadStatus.Downloading or DownloadStatus.Joining } r)
            store.Update(r with { Status = DownloadStatus.Paused });
        PumpVideos();
    });

    public Task ResumeAsync(long id) => Locked(async () =>
    {
        var r = store.Get(id);
        if (r == null || r.Status == DownloadStatus.Finished) return;
        r = r with { Status = DownloadStatus.Queued, Error = null };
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
            await ReAddAsync(r, pause: false);
        }
    });

    public Task DeleteAsync(long id, bool deleteFiles) => Locked(async () =>
    {
        await StopVideoAsync(id);
        var r = store.Get(id);
        if (_gidById.Remove(id, out var gid))
        {
            _idByGid.Remove(gid);
            try { await aria2.RemoveAsync(gid); } catch (Aria2Exception) { }
            await WaitStoppedAsync(gid);
            await TryRemoveResultAsync(gid);
        }
        store.Delete(id);
        if (r?.Kind == DownloadKind.Video)
        {
            // Parts without their record are useless, and a later job with the same name would take them as its own.
            await DeleteDirWithRetryAsync(VideoJobRunner.WorkDir(r.Dir, Path.GetFileNameWithoutExtension(r.FileName)));
            if (deleteFiles && r.Status == DownloadStatus.Finished) await DeleteWithRetryAsync(r.FullPath);
        }
        else if (deleteFiles && r != null)
        {
            await DeleteWithRetryAsync(r.FullPath);
            await DeleteWithRetryAsync(r.FullPath + ".aria2");
        }
        PumpVideos();
    });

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
            var updated = Apply(r, s, now);
            if (s.Status is "complete" or "error")
            {
                _idByGid.Remove(s.Gid);
                _gidById.Remove(id);
                await TryRemoveResultAsync(s.Gid);
                if (s.Status == "error" && updated.DoneBytes > 0 && s.ErrorCode != null && ExpiredCodes.Contains(s.ErrorCode))
                    updated = updated with { Status = DownloadStatus.Expired, Error = ExpiredMessage };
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
    });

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

    private static long? Total(DownloadRecord r, Aria2Status s) => s.TotalLength > 0 ? s.TotalLength : r.TotalBytes;

    // Until aria2 knows the size it hasn't read the .aria2 control file either, so its 0 means "don't know yet".
    private static long Done(DownloadRecord r, Aria2Status s) => s.TotalLength > 0 ? s.CompletedLength : r.DoneBytes;

    /// <summary>Gives an existing record back to aria2, which continues from the file's .aria2 control file.</summary>
    private async Task<DownloadRecord> ReAddAsync(DownloadRecord r, bool pause)
    {
        if (File.Exists(r.FullPath) && !File.Exists(r.FullPath + ".aria2"))
        {
            // Killed before aria2 wrote its control file: nothing says which segments of the (sparse,
            // preallocated) file are real, so start over rather than trust it as a prefix.
            await DeleteWithRetryAsync(r.FullPath);
            r = r with { DoneBytes = 0 };
            Note(r.Id, "progress record was lost, restarted");
        }
        store.Update(r);
        await SendToAria2Async(r, pause);
        return r;
    }

    private async Task SendToAria2Async(DownloadRecord r, bool pause)
    {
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
        var gid = await aria2.AddUriAsync([r.FinalUrl ?? r.Url], options);
        _gidById[r.Id] = gid;
        _idByGid[gid] = r.Id;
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

    private static async Task DeleteWithRetryAsync(string path)
    {
        for (var i = 0; ; i++)
        {
            try
            {
                File.Delete(path);
                return;
            }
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
        await _gate.WaitAsync();
        try
        {
            result = await body();
            snap = Snapshot();
        }
        finally { _gate.Release(); }
        Changed?.Invoke(snap);
        return result;
    }

    private Task Locked(Func<Task> body) => Locked(async () => { await body(); return true; });
}
