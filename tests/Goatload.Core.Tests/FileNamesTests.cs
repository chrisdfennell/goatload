using Goatload.Core.Files;

namespace Goatload.Core.Tests;

public sealed class FileNamesTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("goatload-fn-").FullName;
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }
    private void Touch(string name) => File.WriteAllText(Path.Combine(_dir, name), "");
    private static readonly IReadOnlySet<string> None = new HashSet<string>();

    [Theory]
    [InlineData("a/b\\c:d*?.zip", "a_b_c_d__.zip")]
    [InlineData("CON.txt", "_CON.txt")]
    [InlineData("lpt3", "_lpt3")]
    [InlineData("  name. ", "name")]
    [InlineData("", "download")]
    [InlineData(null, "download")]
    [InlineData("..", "download")]
    [InlineData("résumé 日本.pdf", "résumé 日本.pdf")]
    [InlineData("a\u0001b\tc\u007f.txt", "abc.txt")]
    public void Sanitize_ExactValues(string? input, string expected) =>
        Assert.Equal(expected, FileNames.Sanitize(input));

    [Fact]
    public void Sanitize_LongName_KeepsExtension()
    {
        var s = FileNames.Sanitize(new string('x', 300) + ".iso");
        Assert.True(s.Length <= 200);
        Assert.EndsWith(".iso", s);
    }

    [Fact]
    public void FromUrl_DecodesLastSegment() =>
        Assert.Equal("ubuntu 26.04.iso", FileNames.FromUrl(new Uri("https://x.test/files/ubuntu%2026.04.iso?x=1")));

    [Fact]
    public void FromUrl_NoPath_Download() =>
        Assert.Equal("download", FileNames.FromUrl(new Uri("https://x.test/")));

    [Fact]
    public void Unique_FreeName_AsIs() => Assert.Equal("x.zip", FileNames.Unique(_dir, "x.zip", None));

    [Fact]
    public void Unique_Taken_Gets2()
    {
        Touch("x.zip");
        Assert.Equal("x (2).zip", FileNames.Unique(_dir, "x.zip", None));
    }

    [Fact]
    public void Unique_TakenAndReserved_Gets3()
    {
        Touch("x.zip");
        var reserved = new HashSet<string> { Path.Combine(_dir, "x (2).zip") };
        Assert.Equal("x (3).zip", FileNames.Unique(_dir, "x.zip", reserved));
    }

    [Fact]
    public void Unique_ControlFileOnly_Gets2()
    {
        Touch("x.zip.aria2");
        Assert.Equal("x (2).zip", FileNames.Unique(_dir, "x.zip", None));
    }

    [Fact]
    public void Unique_NoExtension()
    {
        Touch("README");
        Assert.Equal("README (2)", FileNames.Unique(_dir, "README", None));
    }

    [Fact]
    public void Unique_VersionNumber_IsNotSplit()
    {
        Touch("Pack v1.1");
        Assert.Equal("Pack v1.1 (2)", FileNames.Unique(_dir, "Pack v1.1", None));
    }

    [Fact]
    public void Unique_DoubleExtension()
    {
        Touch("archive.tar.gz");
        Assert.Equal("archive (2).tar.gz", FileNames.Unique(_dir, "archive.tar.gz", None));
    }

    [Fact]
    public void Unique_CaseInsensitive()
    {
        Touch("X.ZIP");
        var reserved = new HashSet<string> { Path.Combine(_dir, "X (2).ZIP") };
        Assert.Equal("x (3).zip", FileNames.Unique(_dir, "x.zip", reserved));
    }
}
