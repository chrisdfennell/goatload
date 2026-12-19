using Goatload.Core.Store;
using Goatload.Core.Video;

namespace Goatload.Core.Tests;

public sealed class NetscapeCookiesTests
{
    [Fact]
    public void Netscape_HostOnlyCookie()
    {
        var lines = NetscapeCookies.Format([new BrowserCookie("a.test", true, "/", true, null, "sid", "1")]).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("# Netscape HTTP Cookie File", lines[0]);
        Assert.Equal("a.test\tFALSE\t/\tTRUE\t0\tsid\t1", lines[1]);
    }

    [Fact]
    public void Netscape_DomainCookie()
    {
        var text = NetscapeCookies.Format([new BrowserCookie(".a.test", false, "/v", false, 1893456000L, "k", "v")]);
        Assert.Contains(".a.test\tTRUE\t/v\tFALSE\t1893456000\tk\tv", text);
    }

    [Fact]
    public void Netscape_DomainCookieWithoutDot_GetsDot()
    {
        var text = NetscapeCookies.Format([new BrowserCookie("a.test", false, "/", false, null, "k", "v")]);
        Assert.Contains(".a.test\tTRUE\t/\tFALSE\t0\tk\tv", text);
    }

    [Fact]
    public void Netscape_TabsAndNewlinesInValuesDropTheCookie()
    {
        var text = NetscapeCookies.Format([new BrowserCookie("a.test", true, "/", false, null, "k", "v\nevil.test\tTRUE")]);
        Assert.DoesNotContain("evil", text);
    }
}
