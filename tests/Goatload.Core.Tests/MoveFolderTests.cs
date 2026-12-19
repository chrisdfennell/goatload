using Goatload.Core.Downloads;

namespace Goatload.Core.Tests;

public sealed class MoveFolderTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("goatload-move-").FullName;
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    [Fact]
    public void CopyThenDelete_MovesEverything_AndRemovesSource()
    {
        var from = Path.Combine(_dir, "a", "Show");
        Directory.CreateDirectory(Path.Combine(from, "sub", "empty"));
        File.WriteAllText(Path.Combine(from, "one.bin"), "1");
        File.WriteAllBytes(Path.Combine(from, "sub", "two.bin"), [2, 2, 2]);
        var to = Path.Combine(_dir, "b", "Show (2)");

        DownloadManager.CopyThenDelete(from, to);

        Assert.False(Directory.Exists(from));
        Assert.Equal("1", File.ReadAllText(Path.Combine(to, "one.bin")));
        Assert.Equal([2, 2, 2], File.ReadAllBytes(Path.Combine(to, "sub", "two.bin")));
        Assert.True(Directory.Exists(Path.Combine(to, "sub", "empty")));
    }

    [Fact]
    public void CopyThenDelete_TakenDestination_LeavesBothAlone()
    {
        var from = Path.Combine(_dir, "a");
        Directory.CreateDirectory(from);
        File.WriteAllText(Path.Combine(from, "one.bin"), "mine");
        var to = Path.Combine(_dir, "b");
        Directory.CreateDirectory(to);
        File.WriteAllText(Path.Combine(to, "one.bin"), "theirs");

        Assert.ThrowsAny<IOException>(() => DownloadManager.CopyThenDelete(from, to));
        Assert.Equal("mine", File.ReadAllText(Path.Combine(from, "one.bin")));
        Assert.Equal("theirs", File.ReadAllText(Path.Combine(to, "one.bin")));
    }

    [Fact]
    public void CopyThenDelete_FailedCopy_RemovesPartialCopy_KeepsSource()
    {
        var from = Path.Combine(_dir, "a");
        Directory.CreateDirectory(from);
        File.WriteAllText(Path.Combine(from, "1.bin"), "1");
        var locked = Path.Combine(from, "2.bin");
        File.WriteAllText(locked, "2");
        var to = Path.Combine(_dir, "b", "a");
        using (new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.ThrowsAny<IOException>(() => DownloadManager.CopyThenDelete(from, to));
        Assert.False(Directory.Exists(to));
        Assert.Equal("2", File.ReadAllText(locked));
        Assert.Equal("1", File.ReadAllText(Path.Combine(from, "1.bin")));
    }
}
