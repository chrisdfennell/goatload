using Goatload.Core.Downloads;
using Goatload.Core.Files;
using Goatload.Core.Private;
using Goatload.Core.Store;
using Goatload.Core.Tests.Fakes;

namespace Goatload.Core.Tests;

public sealed class ResetPinTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("goatload-rp-").FullName;
    private readonly DownloadStore _store;
    private readonly FakeAria2 _aria = new();
    private readonly DownloadManager _mgr;

    public ResetPinTests()
    {
        _store = new DownloadStore(Path.Combine(_root, "g.db"));
        _mgr = new DownloadManager(_store, _aria, () => new Settings { DownloadRoot = Path.Combine(_root, "dl") }, TimeProvider.System,
            torrentsDir: Path.Combine(_root, "torrents"));
    }

    public void Dispose()
    {
        _store.Dispose();
        try { Directory.Delete(_root, true); } catch { }
    }

    private Task<DownloadRecord> Add(string name, bool priv, string dir) =>
        _mgr.AddAsync(new NewDownload("https://example.com/" + name, null, null, name, dir, Category.Other, null, priv), start: true);

    [Fact]
    public async Task Reset_RemovesPrivateRows_KeepsPublic()
    {
        var pub = await Add("pub.bin", false, Path.Combine(_root, "dl"));
        var priv = await Add("priv.bin", true, Path.Combine(_root, "p"));

        await _mgr.ForgetPrivateAsync();

        Assert.Null(_store.Get(priv.Id));
        Assert.NotNull(_store.Get(pub.Id));
        Assert.DoesNotContain(_mgr.Current, s => s.Record.IsPrivate);
        Assert.Contains(_mgr.Current, s => s.Record.Id == pub.Id);
    }

    [Fact]
    public async Task Reset_KeepsFilesOnDisk()
    {
        var dir = Path.Combine(_root, "p");
        var done = await Add("done.bin", true, dir);
        var part = await Add("part.bin", true, dir);
        File.WriteAllText(done.FullPath, "x");
        File.WriteAllText(part.FullPath, "y");
        File.WriteAllText(part.FullPath + ".aria2", "z");

        await _mgr.ForgetPrivateAsync();

        Assert.True(File.Exists(done.FullPath));
        Assert.True(File.Exists(part.FullPath));
        Assert.True(File.Exists(part.FullPath + ".aria2"));
    }

    [Fact]
    public async Task Reset_RemovesAria2Jobs()
    {
        var a = await Add("a.bin", true, Path.Combine(_root, "p"));
        var b = await Add("b.bin", true, Path.Combine(_root, "p"));
        var pub = await Add("c.bin", false, Path.Combine(_root, "dl"));
        var gids = new[] { _mgr.GidOf(a.Id)!, _mgr.GidOf(b.Id)! };
        var pubGid = _mgr.GidOf(pub.Id)!;

        await _mgr.ForgetPrivateAsync();

        Assert.All(gids, g => Assert.Contains(g, _aria.Removed));
        Assert.DoesNotContain(pubGid, _aria.Removed);
        Assert.Null(_mgr.GidOf(a.Id));
    }

    [Fact]
    public async Task Reset_DeletesSavedTorrent_OfPrivateTorrent()
    {
        const string hash = "0123456789abcdef0123456789abcdef01234567";
        var r = await _mgr.AddTorrentFileAsync(FakeAria2.Torrent(hash), isPrivate: true);
        var file = r.Record.TorrentFile!;
        Assert.True(File.Exists(file));

        await _mgr.ForgetPrivateAsync();

        Assert.False(File.Exists(file));
        Assert.Null(_store.Get(r.Record.Id));
    }

    [Fact]
    public void Reset_NewPinWorks_OldDoesNot()
    {
        var vault = new PrivateVault(_root);
        vault.Save(new PrivateConfig(PinHash.Create("1234"), @"D:\Private", ["example.org"]));

        vault.ResetPin("567890");

        var c = vault.Load()!;
        Assert.True(c.Pin.Verify("567890"));
        Assert.False(c.Pin.Verify("1234"));
        Assert.Equal(@"D:\Private", c.Folder);
        Assert.Equal(["example.org"], c.Sites);
    }

    [Fact]
    public void ResetPin_WithoutVaultOrWithBadPin_Throws()
    {
        var vault = new PrivateVault(_root);
        Assert.Throws<InvalidOperationException>(() => vault.ResetPin("1234"));
        vault.Save(new PrivateConfig(PinHash.Create("1234"), @"D:\Private", []));
        Assert.Throws<ArgumentException>(() => vault.ResetPin("12"));
        Assert.True(vault.Load()!.Pin.Verify("1234"));
    }
}
