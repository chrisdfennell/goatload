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
        Assert.Equal(isPublic, PrivateFolderCheck.IsPublic(folder, @"C:\Users\c\Downloads", Spread));

    /// <summary>Download root D:\Dl; Video and Music moved out of it, to E:\Vids and F:\.</summary>
    private static Settings Spread => new Settings { DownloadRoot = @"D:\Dl" } with
    {
        CategoryFolders = Enum.GetValues<Files.Category>().ToDictionary(c => c, c => c switch
        {
            Files.Category.Video => @"E:\Vids",
            Files.Category.Music => @"F:\",
            _ => c.ToString(),
        }),
    };

    [Theory]
    [InlineData(@"E:\Vids", true)]
    [InlineData(@"E:\Vids\Private", true)]
    [InlineData(@"F:\Private", true)]
    [InlineData(@"E:\Private", false)]
    public void IsPublic_EveryCategoryFolderCounts(string folder, bool isPublic) =>
        Assert.Equal(isPublic, PrivateFolderCheck.IsPublic(folder, @"C:\Users\c\Downloads", Spread));

    [Theory]
    [InlineData(@"C:\Users\c\Downloads\P", "Pick a private folder outside your Downloads folder.")]
    [InlineData(@"D:\Dl\P", "Pick a private folder outside Goatload's download folder.")]
    [InlineData(@"E:\Vids\P", "Pick a private folder outside every category folder.")]
    [InlineData(@"E:\", "Pick a private folder that holds no category folder.")]
    [InlineData(@"E:\Private", null)]
    public void Problem_NamesWhatClashes(string folder, string? problem) =>
        Assert.Equal(problem, PrivateFolderCheck.Problem(folder, @"C:\Users\c\Downloads", Spread));

    [Fact]
    public void DriveMissing_OnlyWhenTheDriveIsGone()
    {
        var unused = Enumerable.Range('D', 23).Select(c => $"{(char)c}:\\")
            .First(d => !DriveInfo.GetDrives().Any(x => string.Equals(x.Name, d, StringComparison.OrdinalIgnoreCase)));
        Assert.True(PrivateFolderCheck.DriveMissing(Path.Combine(unused, "Private")));
        Assert.False(PrivateFolderCheck.DriveMissing(Path.Combine(Path.GetTempPath(), "goatload-not-made-yet", "Private")));
    }
}
