using System.Text;
using Goatload.Core.Aria2;
using Goatload.Core.Downloads;
using Goatload.Core.Files;
using Goatload.Core.Store;
using Goatload.Core.Tests.Fakes;

namespace Goatload.Core.Tests;

/// <summary>A finished file without an extension gets one from its first bytes, and the category that goes with it.</summary>
public sealed class FinishedNameTests : IDisposable
{
    private static readonly byte[] Zip = [(byte)'P', (byte)'K', 3, 4, 20, 0, 0, 0];
    private readonly string _dir = Directory.CreateTempSubdirectory("goatload-fin-").FullName;
    private readonly DownloadStore _store;
    private readonly FakeAria2 _aria = new();
    private readonly Settings _settings;
    private readonly DownloadManager _mgr;

    public FinishedNameTests()
    {
        _settings = new Settings { DownloadRoot = Path.Combine(_dir, "dl") };
        _store = new DownloadStore(Path.Combine(_dir, "g.db"));
        _mgr = new DownloadManager(_store, _aria, () => _settings, TimeProvider.System);
    }

    public void Dispose()
    {
        _store.Dispose();
        try { Directory.Delete(_dir, true); } catch { }
    }

    private async Task<DownloadRecord> FinishAsync(string name, byte[] content, string? dir = null, bool isPrivate = false, Category? category = null, bool keepName = false)
    {
        var c = category ?? Categorizer.For(name);
        var r = await _mgr.AddAsync(new NewDownload("https://example.com/get/12345", null, null, name, dir ?? _settings.FolderFor(c), c, null, isPrivate, keepName), start: true);
        File.WriteAllBytes(r.FullPath, content);
        var job = _aria.Jobs.Last();
        job.Total = job.Completed = content.Length;
        job.Status = "complete";
        await _mgr.PollOnceAsync();
        return _store.Get(r.Id)!;
    }

    [Fact]
    public async Task ZipWithoutExtension_GetsItAndMovesToCompressed()
    {
        var r = await FinishAsync("my pack - first set", Zip);
        Assert.Equal(DownloadStatus.Finished, r.Status);
        Assert.Equal("my pack - first set.zip", r.FileName);
        Assert.Equal(Category.Compressed, r.Category);
        Assert.Equal(_settings.FolderFor(Category.Compressed), r.Dir);
        Assert.Equal(Zip, File.ReadAllBytes(r.FullPath));
        Assert.Empty(Directory.GetFiles(_settings.FolderFor(Category.Other)));
    }

    [Fact]
    public async Task AgreedToNoEnding_KeepsTheName_CategoryFollowsTheContent()
    {
        var r = await FinishAsync("my pack", Zip, keepName: true);
        Assert.Equal(("my pack", Category.Compressed, _settings.FolderFor(Category.Compressed)), (r.FileName, r.Category, r.Dir));
        Assert.Equal(Zip, File.ReadAllBytes(r.FullPath));
    }

    [Fact]
    public async Task AgreedToNoEnding_NameTakenThere_StaysWhereItIs()
    {
        var taken = Path.Combine(_settings.FolderFor(Category.Compressed), "my pack");
        Directory.CreateDirectory(Path.GetDirectoryName(taken)!);
        File.WriteAllText(taken, "mine");
        var r = await FinishAsync("my pack", Zip, keepName: true);
        Assert.Equal(("my pack", Category.Compressed, _settings.FolderFor(Category.Other)), (r.FileName, r.Category, r.Dir));
        Assert.Equal("mine", File.ReadAllText(taken));
    }

    [Fact]
    public async Task VersionNumber_IsNotAnExtension() =>
        Assert.Equal("Pack_1.1.zip", (await FinishAsync("Pack_1.1", Zip)).FileName);

    [Fact]
    public async Task NameTaken_NothingIsOverwritten()
    {
        var taken = Path.Combine(_settings.FolderFor(Category.Compressed), "pack.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(taken)!);
        File.WriteAllText(taken, "mine");
        var r = await FinishAsync("pack", Zip);
        Assert.Equal("pack (2).zip", r.FileName);
        Assert.Equal("mine", File.ReadAllText(taken));
    }

    [Fact]
    public async Task FolderPickedByHand_Stays()
    {
        var mine = Path.Combine(_dir, "mine");
        var r = await FinishAsync("pack", Zip, mine);
        Assert.Equal((mine, "pack.zip", Category.Compressed), (r.Dir, r.FileName, r.Category));
    }

    [Fact]
    public async Task CategoryPickedByHand_Stays()
    {
        var r = await FinishAsync("pack", Zip, category: Category.Documents);
        Assert.Equal((_settings.FolderFor(Category.Documents), "pack.zip", Category.Documents), (r.Dir, r.FileName, r.Category));
    }

    [Fact]
    public async Task Private_StaysInThePrivateFolder()
    {
        var vault = Path.Combine(_dir, "vault");
        var r = await FinishAsync("pack", Zip, vault, isPrivate: true);
        Assert.Equal((vault, "pack.zip"), (r.Dir, r.FileName));
    }

    [Fact]
    public async Task NameWithExtension_IsLeftAlone() =>
        Assert.Equal("model.blend", (await FinishAsync("model.blend", Zip)).FileName);

    [Fact]
    public async Task ProgramWithoutExtension_NeverGetsOne()
    {
        var r = await FinishAsync("setup", [(byte)'M', (byte)'Z', 0x90, 0]);
        Assert.Equal(("setup", Category.Other), (r.FileName, r.Category));
    }

    [Fact]
    public async Task UnknownContent_KeepsItsName() =>
        Assert.Equal("notes", (await FinishAsync("notes", Encoding.ASCII.GetBytes("just some text"))).FileName);

    [Theory]
    [InlineData("22", "The response status is not successful. status=403")]
    [InlineData("24", "Authorization failed.")]
    public async Task RefusedBeforeAnyByte_SaysWhatToDo(string code, string message)
    {
        var r = await _mgr.AddAsync(new NewDownload("https://example.com/a.zip", null, null, "a.zip", _dir, Category.Compressed, null), start: true);
        var job = _aria.Jobs.Last();
        job.Status = "error";
        job.ErrorCode = code;
        job.ErrorMessage = message;
        await _mgr.PollOnceAsync();
        r = _store.Get(r.Id)!;
        Assert.Equal((DownloadStatus.Failed, DownloadManager.RefusedMessage), (r.Status, r.Error));
    }

    [Fact]
    public async Task ServerTrouble_KeepsItsOwnMessage()
    {
        var r = await _mgr.AddAsync(new NewDownload("https://example.com/a.zip", null, null, "a.zip", _dir, Category.Compressed, null), start: true);
        var job = _aria.Jobs.Last();
        job.Status = "error";
        job.ErrorCode = "22";
        job.ErrorMessage = "The response status is not successful. status=500";
        await _mgr.PollOnceAsync();
        Assert.Equal(job.ErrorMessage, _store.Get(r.Id)!.Error);
    }
}
