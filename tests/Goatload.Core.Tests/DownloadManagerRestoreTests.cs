using Goatload.Core.Aria2;
using Goatload.Core.Downloads;
using Goatload.Core.Files;
using Goatload.Core.Store;

namespace Goatload.Core.Tests;

public sealed class DownloadManagerRestoreTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("goatload-rs-").FullName;
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private sealed class PickyAria2 : IAria2
    {
        public List<string> Added { get; } = [];
        public Task<string> AddUriAsync(IReadOnlyList<string> uris, IReadOnlyDictionary<string, object> options)
        {
            if (uris[0].Contains("bad")) throw new Aria2Exception(1, "refused");
            Added.Add(uris[0]);
            return Task.FromResult("gid" + Added.Count);
        }
        public Task<IReadOnlyList<Aria2Status>> TellAllAsync() => Task.FromResult<IReadOnlyList<Aria2Status>>([]);
        public Task<string> AddTorrentAsync(byte[] t, IReadOnlyDictionary<string, object> o) => throw new NotSupportedException();
        public Task<Aria2Status> TellStatusAsync(string gid) => throw new NotSupportedException();
        public Task PauseAsync(string gid) => Task.CompletedTask;
        public Task UnpauseAsync(string gid) => Task.CompletedTask;
        public Task RemoveAsync(string gid) => Task.CompletedTask;
        public Task RemoveDownloadResultAsync(string gid) => Task.CompletedTask;
        public Task<IReadOnlyList<Aria2File>> GetFilesAsync(string gid) => throw new NotSupportedException();
        public Task ChangeOptionAsync(string gid, IReadOnlyDictionary<string, string> o) => Task.CompletedTask;
        public Task ChangeGlobalOptionAsync(IReadOnlyDictionary<string, string> o) => Task.CompletedTask;
        public Task<string> GetVersionAsync() => Task.FromResult("1.37.0");
        public Task ShutdownAsync() => Task.CompletedTask;
    }

    [Fact]
    public async Task RestoreAsync_OneRefusedRecord_DoesNotStopTheOthers()
    {
        using var store = new DownloadStore(Path.Combine(_dir, "g.db"));
        DownloadRecord Rec(string url, int minute) => new()
        {
            Url = url, FileName = Path.GetFileName(url), Dir = _dir, Category = Category.Other,
            Status = DownloadStatus.Downloading, CreatedAt = DateTimeOffset.UnixEpoch.AddMinutes(minute),
        };
        var bad = store.Insert(Rec("https://x.test/bad.bin", 1));
        store.Insert(Rec("https://x.test/good.bin", 2));
        var aria = new PickyAria2();
        var mgr = new DownloadManager(store, aria, () => new Settings(), TimeProvider.System);

        await mgr.RestoreAsync();

        Assert.Equal(["https://x.test/good.bin"], aria.Added);
        var failed = store.Get(bad)!;
        Assert.Equal(DownloadStatus.Failed, failed.Status);
        Assert.Contains("refused", failed.Error);
    }
}
