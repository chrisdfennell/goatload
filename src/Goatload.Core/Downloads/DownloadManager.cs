using Goatload.Core.Aria2;
using Goatload.Core.Files;
using Goatload.Core.Store;

namespace Goatload.Core.Downloads;

public sealed record NewDownload(
    string Url, string? FinalUrl, string? PageUrl, string FileName, string Dir, Category Category,
    RequestHeaders? Headers, bool IsPrivate = false);

public sealed record DownloadSnapshot(DownloadRecord Record, long SpeedBps, int Connections, string? Bitfield, int NumPieces);

/// <summary>
/// Owns the link between store records and aria2 jobs. GIDs live only in memory: after a restart
/// <see cref="RestoreAsync"/> re-adds every unfinished record from the store.
/// </summary>
// settings is part of the planned constructor (later milestones read it); M1's engine options are global in aria2.
#pragma warning disable CS9113
public sealed class DownloadManager(DownloadStore store, IAria2 aria2, Func<Settings> settings, TimeProvider time)
#pragma warning restore CS9113
{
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
            if (_gidById.ContainsKey(r.Id)) continue;
            try { await ReAddAsync(r, pause: r.Status == DownloadStatus.Paused); }
            catch (Aria2Exception e)
            {
                // aria2 refused this one job: show it as failed, keep restoring the rest.
                store.Update(r with { Status = DownloadStatus.Failed, Error = "Couldn't restart: " + e.Message });
            }
        }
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
        // Names of downloads that haven't written their file yet are taken too, so two quick adds never collide.
        var reserved = store.ListAll()
            .Where(r => r.Status != DownloadStatus.Finished)
            .Select(r => r.FullPath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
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

    public Task PauseAsync(long id) => Locked(async () =>
    {
        if (_gidById.TryGetValue(id, out var gid))
        {
            try { await aria2.PauseAsync(gid); }
            catch (Aria2Exception) { } // already stopped or paused
        }
        if (store.Get(id) is { Status: DownloadStatus.Queued or DownloadStatus.Downloading } r)
            store.Update(r with { Status = DownloadStatus.Paused });
    });

    public Task ResumeAsync(long id) => Locked(async () =>
    {
        var r = store.Get(id);
        if (r == null || r.Status == DownloadStatus.Finished) return;
        r = r with { Status = DownloadStatus.Queued, Error = null };
        if (_gidById.TryGetValue(id, out var gid))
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
        var r = store.Get(id);
        if (_gidById.Remove(id, out var gid))
        {
            _idByGid.Remove(gid);
            try { await aria2.RemoveAsync(gid); } catch (Aria2Exception) { }
            await WaitStoppedAsync(gid);
            await TryRemoveResultAsync(gid);
        }
        store.Delete(id);
        if (deleteFiles && r != null)
        {
            await DeleteWithRetryAsync(r.FullPath);
            await DeleteWithRetryAsync(r.FullPath + ".aria2");
        }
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

    private IReadOnlyList<DownloadSnapshot> Snapshot()
    {
        // Called inside the gate, so the gid map and last statuses are consistent.
        var list = store.ListAll().Select(r =>
        {
            Aria2Status? s = _gidById.TryGetValue(r.Id, out var gid) && _lastStatus.TryGetValue(gid, out var st) ? st : null;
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
