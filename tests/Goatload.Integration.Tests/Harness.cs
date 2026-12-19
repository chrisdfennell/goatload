using System.Security.Cryptography;
using Goatload.Core;
using Goatload.Core.Aria2;
using Goatload.Core.Downloads;
using Goatload.Core.Files;
using Goatload.Core.Store;

namespace Goatload.Integration.Tests;

/// <summary>Test server + real aria2 + store + manager in a temp folder.</summary>
public sealed class Harness : IAsyncDisposable
{
    public TestServer Server { get; private set; } = null!;
    public Aria2Process Aria { get; set; } = null!;
    public DownloadStore Store { get; private set; } = null!;
    public DownloadManager Manager { get; set; } = null!;
    public string Root { get; } = Directory.CreateTempSubdirectory("goatload-it-").FullName;
    public string DownloadDir => Path.Combine(Root, "dl");
    public Settings Settings { get; set; } = new();

    public static async Task<Harness> StartAsync()
    {
        var h = new Harness();
        h.Server = await TestServer.StartAsync();
        h.Aria = await Aria2Fixture.StartAsync();
        h.Store = new DownloadStore(Path.Combine(h.Root, "goatload.db"));
        h.Manager = h.NewManager();
        return h;
    }

    public DownloadManager NewManager() =>
        new(Store, Aria.Client, () => Settings, TimeProvider.System,
            new Goatload.Core.Video.VideoJobRunner(HlsFixture.YtDlp, HlsFixture.FfmpegDir, Path.Combine(Root, "tmp")),
            Path.Combine(Root, "torrents"));

    public NewDownload File(string path, string name = "big.bin", RequestHeaders? headers = null) =>
        new(Server.Url(path).ToString(), null, null, name, DownloadDir, Categorizer.For(name), headers);

    public DownloadRecord Get(long id) => Store.Get(id)!;

    public async Task<DownloadRecord> WaitAsync(long id, Func<DownloadRecord, bool> until, int seconds = 60)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (true)
        {
            await Manager.PollOnceAsync();
            var r = Get(id);
            if (until(r)) return r;
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException($"record {id} still {r.Status} ({r.DoneBytes} bytes, error {r.Error}); aria2: {string.Join(" | ", Aria.RecentOutput.TakeLast(5))}");
            await Task.Delay(200);
        }
    }

    public Task<DownloadRecord> WaitFinishedAsync(long id) =>
        WaitAsync(id, r => r.Status is DownloadStatus.Finished or DownloadStatus.Failed or DownloadStatus.Expired);

    public string BigHash { get; } = Convert.ToHexString(SHA256.HashData(Big()));
    private static byte[] Big() { var b = new byte[64 * 1024 * 1024]; new Random(42).NextBytes(b); return b; }
    public static string HashOf(string path) => Convert.ToHexString(SHA256.HashData(System.IO.File.ReadAllBytes(path)));

    public async ValueTask DisposeAsync()
    {
        await Aria.DisposeAsync();
        Store.Dispose();
        await Server.DisposeAsync();
        try { Directory.Delete(Root, true); } catch { }
    }
}
