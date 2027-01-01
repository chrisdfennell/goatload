using System.Text;
using Goatload.Core.Aria2;

namespace Goatload.Core.Tests.Fakes;

/// <summary>
/// In-memory aria2 for torrent flows. A fake torrent is <see cref="Torrent"/>'s bytes; the info hash is read from
/// them. Like aria2 1.37 it accepts a hash it already holds, unless <see cref="RefuseHeldHashes"/> is set.
/// </summary>
public sealed class FakeAria2 : IAria2
{
    public sealed class Job
    {
        public required string Gid { get; init; }
        public string Status { get; set; } = "active";
        public string? InfoHash { get; set; }
        public string? Name { get; set; }
        public IReadOnlyList<string>? Uris { get; init; }
        public Dictionary<string, object> Options { get; } = [];
        public bool Seeder { get; set; }
        public long Upload { get; set; }
        public long Total { get; set; }
        public long Completed { get; set; }
        public string? ErrorCode { get; set; }
        public string? ErrorMessage { get; set; }
    }

    public List<Job> Jobs { get; } = [];
    /// <summary>Every gid passed to RemoveAsync, in order.</summary>
    public List<string> Removed { get; } = [];
    public string TorrentName { get; set; } = "Thing";
    public bool RefuseHeldHashes { get; set; }
    /// <summary>AddUriAsync throws, like aria2 refusing a job (or gone mid-call).</summary>
    public bool RefuseUris { get; set; }
    public IReadOnlyList<Aria2File> Files { get; set; } = [new(1, "a.bin", 100, 0, true), new(2, "b.bin", 200, 0, true)];

    public static byte[] Torrent(string hash) => Encoding.ASCII.GetBytes("d4:hash40:" + hash + "e");

    private static string? HashIn(byte[] torrent)
    {
        var s = Encoding.ASCII.GetString(torrent);
        var at = s.IndexOf("hash40:", StringComparison.Ordinal);
        return at < 0 ? null : s.Substring(at + 7, 40);
    }

    private int _next;
    private string NextGid() => "gid" + ++_next;

    private IEnumerable<Job> Live => Jobs.Where(j => j.Status is "active" or "waiting" or "paused");

    public Task<string> AddUriAsync(IReadOnlyList<string> uris, IReadOnlyDictionary<string, object> options)
    {
        if (RefuseUris) throw new Aria2Exception(1, "refused");
        var j = new Job { Gid = NextGid(), Uris = uris };
        foreach (var (k, v) in options) j.Options[k] = v;
        Jobs.Add(j);
        return Task.FromResult(j.Gid);
    }

    public Task<string> AddTorrentAsync(byte[] torrent, IReadOnlyDictionary<string, object> options)
    {
        var hash = HashIn(torrent) ?? throw new Aria2Exception(1, "Bad torrent");
        if (RefuseHeldHashes && Live.Any(j => j.InfoHash == hash)) throw new Aria2Exception(1, $"InfoHash {hash} is already registered.");
        var j = new Job { Gid = NextGid(), InfoHash = hash, Name = TorrentName, Total = Files.Sum(f => f.Length) };
        foreach (var (k, v) in options) j.Options[k] = v;
        if ((string?)options.GetValueOrDefault("pause") == "true") j.Status = "paused";
        Jobs.Add(j);
        return Task.FromResult(j.Gid);
    }

    /// <summary>Real aria2 with bt-save-metadata writes "&lt;infohash&gt;.torrent" into the job's dir, then completes.</summary>
    public void CompleteMetadata(string gid, string hash)
    {
        var j = Jobs.Single(x => x.Gid == gid);
        File.WriteAllBytes(Path.Combine((string)j.Options["dir"], hash + ".torrent"), Torrent(hash));
        j.Status = "complete";
    }

    private static Aria2Status StatusOf(Job j) => new(j.Gid, j.Status, j.Total, j.Completed, 0, j.Upload, 0, 0, null, 0,
        j.ErrorCode, j.ErrorMessage, j.Seeder, j.InfoHash, [], j.Name);

    public Task<Aria2Status> TellStatusAsync(string gid) =>
        Jobs.FirstOrDefault(j => j.Gid == gid) is { } j ? Task.FromResult(StatusOf(j)) : throw new Aria2Exception(1, "not found");

    public Task<IReadOnlyList<Aria2Status>> TellAllAsync() => Task.FromResult<IReadOnlyList<Aria2Status>>([.. Jobs.Select(StatusOf)]);

    public Task PauseAsync(string gid) { Jobs.Single(j => j.Gid == gid).Status = "paused"; return Task.CompletedTask; }
    public Task UnpauseAsync(string gid) { Jobs.Single(j => j.Gid == gid).Status = "active"; return Task.CompletedTask; }

    public Task RemoveAsync(string gid)
    {
        Removed.Add(gid);
        if (Jobs.FirstOrDefault(j => j.Gid == gid) is { } j) j.Status = "removed";
        return Task.CompletedTask;
    }

    public Task RemoveDownloadResultAsync(string gid)
    {
        Jobs.RemoveAll(j => j.Gid == gid && j.Status is "removed" or "complete" or "error");
        return Task.CompletedTask;
    }

    /// <summary>Like aria2 1.37 on Windows: "&lt;dir&gt;/&lt;name&gt;/&lt;file&gt;", characters Windows forbids percent-encoded.</summary>
    public Task<IReadOnlyList<Aria2File>> GetFilesAsync(string gid)
    {
        var j = Jobs.Single(x => x.Gid == gid);
        var root = ((string)j.Options["dir"]).Replace('\\', '/').TrimEnd('/') + "/" + Encode(j.Name ?? "") + "/";
        return Task.FromResult<IReadOnlyList<Aria2File>>([.. Files.Select(f => f with { Path = root + f.Path })]);
    }

    private static string Encode(string s) => string.Concat(s.Select(c => "<>:\"|?*".Contains(c) ? $"%{(int)c:X2}" : c.ToString()));

    public Dictionary<string, string> Global { get; } = [];

    public Task ChangeOptionAsync(string gid, IReadOnlyDictionary<string, string> o) => Task.CompletedTask;

    public Task ChangeGlobalOptionAsync(IReadOnlyDictionary<string, string> o)
    {
        foreach (var (k, v) in o) Global[k] = v;
        return Task.CompletedTask;
    }
    public Task<string> GetVersionAsync() => Task.FromResult("1.37.0");
    public Task ShutdownAsync() => Task.CompletedTask;
}
