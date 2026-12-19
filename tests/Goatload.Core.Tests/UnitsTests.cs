using Goatload.Core.Files;

namespace Goatload.Core.Tests;

public sealed class UnitsTests
{
    [Theory]
    [InlineData(0L, "0 B")]
    [InlineData(1023L, "1023 B")]
    [InlineData(1536L, "1.5 KB")]
    [InlineData(6_549_825_126L, "6.1 GB")]
    public void Size(long bytes, string expected) => Assert.Equal(expected, Units.Size(bytes));

    [Fact]
    public void Speed() => Assert.Equal("29.6 MB/s", Units.Speed(31_000_000));

    [Fact]
    public void Eta_Minutes() => Assert.Equal("2m", Units.Eta(120_000_000, 1_000_000));

    [Fact]
    public void Eta_NoSpeed() => Assert.Equal("--", Units.Eta(5, 0));

    [Fact]
    public void Transfer_FormatsRatio() =>
        Assert.Equal("\u2193 1.2 GB  \u2191 1.1 GB  ratio 0.92", Units.Transfer(1_288_490_189, 1_181_116_006));

    [Fact]
    public void Transfer_ZeroDown() => Assert.Equal("\u2193 0 B  \u2191 5 B  ratio --", Units.Transfer(0, 5));

    [Fact]
    public void Invariant_InOtherCulture()
    {
        var old = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            Assert.Equal("1.5 KB", Units.Size(1536));
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = old; }
    }
}
