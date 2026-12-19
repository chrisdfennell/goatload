using Goatload.Core.Private;

namespace Goatload.Core.Tests;

public sealed class PrivateSitesTests
{
    [Theory]
    [InlineData("https://www.Example.com/videos", "example.com")]
    [InlineData("*.example.com", "example.com")]
    [InlineData("example.com.", "example.com")]
    [InlineData("example.com:8443", "example.com")]
    [InlineData("bücher.example", "xn--bcher-kva.example")]
    [InlineData("  ", null)]
    [InlineData("example,com", null)]
    [InlineData("example.com;", null)]
    [InlineData("exa_mple.com", null)]
    [InlineData("localhost", null)]
    [InlineData("https://user:pass@example.com", "example.com")]
    [InlineData("user@example.com", "example.com")]
    public void Normalize_Table(string entry, string? expected) => Assert.Equal(expected, PrivateSites.Normalize(entry));

    private static readonly string[] Sites = ["example.com"];

    [Fact] public void Matches_Subdomain() => Assert.True(PrivateSites.Matches(new Uri("https://cdn.example.com/a"), Sites));
    [Fact] public void Matches_Exact() => Assert.True(PrivateSites.Matches(new Uri("https://example.com/a"), Sites));
    [Fact] public void Matches_TrailingDotHost() => Assert.True(PrivateSites.Matches(new Uri("https://cdn.example.com./a"), Sites));
    [Fact] public void NoMatch_Suffix() => Assert.False(PrivateSites.Matches(new Uri("https://badexample.com/a"), Sites));

    [Fact]
    public void AnyMatches_PageOrFinalOrReferrer() =>
        Assert.True(PrivateSites.AnyMatches(Sites, new Uri("https://other.test/"), null, new Uri("https://example.com/p")));

    [Fact]
    public void ParseLines_NormalizesDedupesAndFlagsBadLines()
    {
        var (sites, bad) = PrivateSites.ParseLines("https://www.Example.com/videos\r\n\r\nnot a site\n*.example.com\nexample.org\n");
        Assert.Equal(["example.com", "example.org"], sites);
        Assert.Equal([3], bad);
    }
}
