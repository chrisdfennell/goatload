using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Goatload.Core.Ipc;

namespace Goatload.Core.Tests;

public sealed class MessagesTests
{
    private static JsonElement Catch(Action<JsonObject>? change = null)
    {
        var o = new JsonObject
        {
            ["type"] = "catch",
            ["url"] = "https://x.test/a.zip",
            ["finalUrl"] = "https://cdn.x.test/a.zip",
            ["referrer"] = "https://x.test/page",
            ["filename"] = "a.zip",
            ["fileSize"] = 12345,
            ["mime"] = "application/zip",
            ["cookies"] = "a=b",
            ["userAgent"] = "UA/1",
            ["window"] = new JsonObject { ["left"] = 10, ["top"] = 20, ["width"] = 800, ["height"] = 600 },
            ["private"] = false,
        };
        change?.Invoke(o);
        return JsonDocument.Parse(o.ToJsonString()).RootElement;
    }

    [Fact]
    public void Catch_ParsesFullMessage()
    {
        Assert.True(Messages.TryParseCatch(Catch(), out var r, out var err), err);
        Assert.Equal(new Uri("https://x.test/a.zip"), r!.Url);
        Assert.Equal(new Uri("https://cdn.x.test/a.zip"), r.FinalUrl);
        Assert.Equal(new Uri("https://x.test/page"), r.Referrer);
        Assert.Equal("a.zip", r.FileName);
        Assert.Equal(12345, r.Size);
        Assert.Equal("application/zip", r.Mime);
        Assert.Equal("a=b", r.Cookies);
        Assert.Equal("UA/1", r.UserAgent);
        Assert.Equal(new ScreenRect(10, 20, 800, 600), r.Window);
        Assert.False(r.Private);
    }

    [Theory]
    [InlineData("file:///C:/Windows/win.ini")]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/plain,hi")]
    [InlineData("/relative/path")]
    [InlineData("")]
    public void Catch_RejectsFileAndJavascriptUrls(string url)
    {
        Assert.False(Messages.TryParseCatch(Catch(o => o["url"] = url), out var r, out var err));
        Assert.Null(r);
        Assert.NotNull(err);
    }

    [Fact]
    public void Catch_RejectsOverlongUrl() =>
        Assert.False(Messages.TryParseCatch(Catch(o => o["url"] = "https://x.test/" + new string('a', 8200)), out _, out _));

    [Fact]
    public void Catch_RejectsWrongType() =>
        Assert.False(Messages.TryParseCatch(Catch(o => o["type"] = "hello"), out _, out _));

    [Fact]
    public void Catch_BadFinalUrl_Dropped()
    {
        Assert.True(Messages.TryParseCatch(Catch(o => o["finalUrl"] = "file:///C:/x"), out var r, out _));
        Assert.Null(r!.FinalUrl);
    }

    [Theory]
    [InlineData("..\\..\\evil.exe")]
    [InlineData("../../evil.exe")]
    [InlineData("C:\\Windows\\evil.exe")]
    public void Catch_SanitizesFileName(string name)
    {
        Assert.True(Messages.TryParseCatch(Catch(o => o["filename"] = name), out var r, out _));
        Assert.DoesNotContain('\\', r!.FileName!);
        Assert.DoesNotContain('/', r.FileName!);
        Assert.EndsWith("evil.exe", r.FileName);
        Assert.False(r.FileName!.StartsWith('.'));
    }

    [Fact]
    public void Catch_DeviceName_Prefixed()
    {
        Assert.True(Messages.TryParseCatch(Catch(o => o["filename"] = "CON"), out var r, out _));
        Assert.Equal("_CON", r!.FileName);
    }

    [Fact]
    public void Catch_EmptyFileName_IsNull()
    {
        Assert.True(Messages.TryParseCatch(Catch(o => o["filename"] = ""), out var r, out _));
        Assert.Null(r!.FileName);
    }

    [Fact]
    public void Catch_CapsCookieLength()
    {
        var big = string.Join("; ", Enumerable.Range(0, 2000).Select(i => $"c{i}=value{i}"));
        Assert.True(big.Length > 16384);
        Assert.True(Messages.TryParseCatch(Catch(o => { o["cookies"] = big; o["userAgent"] = new string('u', 5000); }), out var r, out _));
        Assert.True(r!.Cookies!.Length <= 16384);
        Assert.StartsWith("c0=value0; c1=value1", r.Cookies);
        Assert.False(r.Cookies.EndsWith(";") || r.Cookies.EndsWith(" "));
        Assert.True(r.UserAgent!.Length <= 1024);
    }

    [Fact]
    public void Catch_NegativeSize_IsNull()
    {
        Assert.True(Messages.TryParseCatch(Catch(o => o["fileSize"] = -1), out var r, out _));
        Assert.Null(r!.Size);
        Assert.True(Messages.TryParseCatch(Catch(o => o["fileSize"] = null), out r, out _));
        Assert.Null(r!.Size);
    }

    [Fact]
    public void Catch_WrongFieldTypes_DoNotThrow()
    {
        Assert.True(Messages.TryParseCatch(Catch(o => { o["fileSize"] = "big"; o["window"] = "x"; o["private"] = "yes"; o["cookies"] = 5; }), out var r, out _));
        Assert.Null(r!.Size);
        Assert.Null(r.Window);
        Assert.False(r.Private);
        Assert.Null(r.Cookies);
    }

    [Fact]
    public void NotAnObject_Rejected() =>
        Assert.False(Messages.TryParseCatch(JsonDocument.Parse("[1,2]").RootElement, out _, out _));

    [Theory]
    [InlineData("catch", true)]
    [InlineData("hello", true)]
    [InlineData("args", true)]
    [InlineData("quit", true)]
    [InlineData("rm -rf", false)]
    public void TypeOf_KnownTypesOnly(string type, bool ok) =>
        Assert.Equal(ok ? type : null, Messages.TypeOf(JsonDocument.Parse($"{{\"type\":\"{type}\"}}").RootElement));

    [Fact]
    public void Reply_HasExactShape()
    {
        var json = Encoding.UTF8.GetString(Messages.Reply(true, true, new Settings()));
        Assert.Equal("{\"ok\":true,\"accepted\":true,\"rules\":{\"minBytes\":1048576,\"excludedExts\":[]}}", json);
        var custom = Encoding.UTF8.GetString(Messages.Reply(true, false, new Settings { MinCatchBytes = 5, ExcludedExts = ["pdf"] }));
        Assert.Equal("{\"ok\":true,\"accepted\":false,\"rules\":{\"minBytes\":5,\"excludedExts\":[\"pdf\"]}}", custom);
    }
}

public sealed class HeaderInjectionTests
{
    [Fact]
    public void Catch_StripsLineBreaksFromHeaderValues()
    {
        var json = """{"type":"catch","url":"https://x.test/a","cookies":"a=b\r\nX-Evil: 1","userAgent":"UA\n2","referrer":"https://x.test/\r\nX: y","mime":"a/b\r\n"}""";
        Assert.True(Messages.TryParseCatch(System.Text.Json.JsonDocument.Parse(json).RootElement, out var r, out _));
        Assert.DoesNotContain('\n', r!.Cookies!);
        Assert.DoesNotContain('\r', r.Cookies!);
        Assert.DoesNotContain('\n', r.UserAgent!);
        Assert.DoesNotContain('\n', r.Mime!);
        Assert.True(r.Referrer == null || !r.Referrer.OriginalString.Contains('\n'));
    }
}
