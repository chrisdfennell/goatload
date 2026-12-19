using Goatload.Core.Private;

namespace Goatload.Core.Tests;

public sealed class PrivateVaultTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("goatload-pv-").FullName;
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    [Fact]
    public void SaveLoad_RoundTrip()
    {
        var vault = new PrivateVault(_dir);
        Assert.False(vault.Exists);
        Assert.Null(vault.Load());
        var pin = PinHash.Create("4821");
        vault.Save(new PrivateConfig(pin, @"D:\Private", ["example.org"]));
        Assert.True(vault.Exists);
        var c = vault.Load()!;
        Assert.Equal(pin.Salt, c.Pin.Salt);
        Assert.Equal(pin.Hash, c.Pin.Hash);
        Assert.Equal(pin.Iterations, c.Pin.Iterations);
        Assert.Equal(@"D:\Private", c.Folder);
        Assert.Equal(["example.org"], c.Sites);
        Assert.True(c.Pin.Verify("4821"));
    }

    [Fact]
    public void File_HasNoPlaintextSite()
    {
        new PrivateVault(_dir).Save(new PrivateConfig(PinHash.Create("4821"), @"D:\Private", ["example.org"]));
        var bytes = File.ReadAllBytes(Path.Combine(_dir, "private.bin"));
        Assert.Equal(-1, bytes.AsSpan().IndexOf("example.org"u8));
    }

    [Fact]
    public void PrepareFolder_SetsHidden()
    {
        var f = Path.Combine(_dir, "priv");
        PrivateVault.PrepareFolder(f);
        Assert.True(File.GetAttributes(f).HasFlag(FileAttributes.Hidden));
    }

    [Theory]
    [InlineData(@"C:\Users\c\Downloads\x", false)]
    [InlineData(@"C:\Users\c\Downloads", false)]
    [InlineData(@"C:\Users\c\DownloadsX", true)]
    [InlineData(@"D:\Private", true)]
    public void IsOutside(string folder, bool outside) =>
        Assert.Equal(outside, PrivateFolderCheck.IsOutside(folder, @"C:\Users\c\Downloads"));

    [Theory]
    [InlineData(@"C:\Users\c\Downloads", true)]
    [InlineData(@"C:\Users\c\Downloads\x", true)]
    [InlineData(@"D:\Dl", true)]
    [InlineData(@"D:\Dl\Video", true)]
    [InlineData(@"D:\Private", false)]
    [InlineData(@"C:\Users\c\DownloadsX", false)]
    public void IsPublic(string folder, bool isPublic) =>
        Assert.Equal(isPublic, PrivateFolderCheck.IsPublic(folder, @"C:\Users\c\Downloads", @"D:\Dl"));

    [Fact]
    public void DriveMissing_OnlyWhenTheDriveIsGone()
    {
        var unused = Enumerable.Range('D', 23).Select(c => $"{(char)c}:\\")
            .First(d => !DriveInfo.GetDrives().Any(x => string.Equals(x.Name, d, StringComparison.OrdinalIgnoreCase)));
        Assert.True(PrivateFolderCheck.DriveMissing(Path.Combine(unused, "Private")));
        Assert.False(PrivateFolderCheck.DriveMissing(Path.Combine(Path.GetTempPath(), "goatload-not-made-yet", "Private")));
    }
}
