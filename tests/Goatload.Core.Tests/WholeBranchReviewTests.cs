using Goatload.Core.Downloads;
using Goatload.Core.Files;
using Goatload.Core.Store;
using Goatload.Core.Tests.Fakes;

namespace Goatload.Core.Tests;

/// <summary>Findings of the whole-branch review of M5 (see the M5 review notes).</summary>
public sealed class WholeBranchReviewTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("goatload-wb-").FullName;
    private readonly DownloadStore _store;
    private readonly FakeAria2 _aria = new();
    private readonly DownloadManager _mgr;

    private string Dl => Path.Combine(_root, "dl");
    private string Priv => Path.Combine(_root, "private");

    public WholeBranchReviewTests()
    {
        Directory.CreateDirectory(Dl);
        _store = new DownloadStore(Path.Combine(_root, "g.db"));
        _mgr = new DownloadManager(_store, _aria, () => new Settings { DownloadRoot = Dl }, TimeProvider.System,
            torrentsDir: Path.Combine(_root, "torrents"));
    }

    public void Dispose()
    {
        _store.Dispose();
        try { Directory.Delete(_root, true); } catch { }
    }

    private long Insert(string name, DownloadStatus status, long done = 0, bool isPrivate = false, string? dir = null,
        long? total = null, DownloadKind kind = DownloadKind.File, string? url = null) => _store.Insert(new DownloadRecord
        {
            Kind = kind,
            Url = url ?? "https://example.com/" + name,
            FileName = name,
            Dir = dir ?? Dl,
            Category = Category.Other,
            Status = status,
            DoneBytes = done,
            TotalBytes = total,
            IsPrivate = isPrivate,
            CreatedAt = DateTimeOffset.UtcNow,
        });

    private static RequestHeaders NoHeaders => new(null, null, null);

    // Finding 1: "Download privately" never resumes a public row.

    [Fact]
    public async Task ResumeFromCatch_Private_NeverMatchesAPublicRow()
    {
        var id = Insert("a.zip", DownloadStatus.Failed, done: 10);

        var resumed = await _mgr.ResumeFromCatchAsync("https://example.com/a.zip", null, NoHeaders, isPrivate: true);

        Assert.Null(resumed);
        Assert.Empty(_aria.Jobs);
        Assert.Equal(DownloadStatus.Failed, _store.Get(id)!.Status);
    }

    [Fact]
    public async Task ResumeFromCatch_Private_SkipsNewerPublicRow_ResumesOlderPrivateOne()
    {
        Directory.CreateDirectory(Priv);
        var priv = Insert("a.zip", DownloadStatus.Expired, done: 10, isPrivate: true, dir: Priv);
        Insert("a.zip", DownloadStatus.Failed, done: 10);

        var resumed = await _mgr.ResumeFromCatchAsync("https://example.com/a.zip", null, NoHeaders, isPrivate: true);

        Assert.Equal(priv, resumed?.Id);
        Assert.Equal(Priv, Assert.Single(_aria.Jobs).Options["dir"]);
    }

    [Fact]
    public async Task ResumeFromCatch_Public_StillResumesPublicRow()
    {
        var id = Insert("a.zip", DownloadStatus.Failed, done: 10);

        var resumed = await _mgr.ResumeFromCatchAsync("https://example.com/a.zip", null, NoHeaders);

        Assert.Equal(id, resumed?.Id);
    }

    /// <summary>Source guard: the router works out isPrivate before it looks for a row to resume, and passes it on.</summary>
    [Fact]
    public void Router_DecidesPrivateBeforeResuming()
    {
        var router = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Goatload.App", "MessageRouter.cs"));
        var decide = router.IndexOf("var isPrivate = PrivateRules.DefaultPrivate(req", StringComparison.Ordinal);
        var resume = router.IndexOf("ResumeFromCatchAsync(", StringComparison.Ordinal);
        Assert.True(decide >= 0 && resume > decide, "isPrivate must be worked out before ResumeFromCatchAsync");
        Assert.Contains("headers, isPrivate)", router);
    }

    internal static string RepoRoot()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "Goatload.slnx"))) root = root.Parent;
        return root!.FullName;
    }
}
