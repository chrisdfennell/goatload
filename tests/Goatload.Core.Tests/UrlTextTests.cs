using Goatload.Core.Ui;

namespace Goatload.Core.Tests;

public sealed class UrlTextTests
{
    [Fact]
    public void Extract_FindsUrlsAmongText() =>
        Assert.Equal(["https://a.test/x.zip", "ftp://b.test/y.iso", "http://c.test/z?q=1"],
            UrlText.Extract("get https://a.test/x.zip and (ftp://b.test/y.iso).\nalso <http://c.test/z?q=1>, thanks").Select(u => u.OriginalString));

    [Fact]
    public void Extract_IgnoresOtherSchemes() =>
        Assert.Empty(UrlText.Extract("javascript:alert(1) file:///C:/x.txt mailto:a@b.test data:text/plain,hi"));

    [Fact]
    public void Extract_Dedupes() =>
        Assert.Single(UrlText.Extract("https://a.test/x https://a.test/x\nhttps://a.test/x"));

    [Fact]
    public void Extract_NullOrEmpty() => Assert.Empty(UrlText.Extract(null));
}
