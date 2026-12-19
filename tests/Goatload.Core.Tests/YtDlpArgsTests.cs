using Goatload.Core.Video;

namespace Goatload.Core.Tests;

public sealed class YtDlpArgsTests
{
    private static VideoJobSpec Spec(int? height = null, string? ua = null, string? cookies = null, Uri? referer = null, string? ffmpeg = null, string target = "https://media.test/watch/1") =>
        new(new Uri(target), referer, "clip", @"C:\dl", height, ua, cookies, ffmpeg);

    [Fact]
    public void Build_Default_HasPinnedArgsInOrder()
    {
        var a = YtDlpArgs.Build(Spec());
        Assert.Equal(new[]
        {
            "--ignore-config", "--newline", "--no-colors", "--no-playlist", "--no-mtime",
            "--progress-template", "download:GL|%(progress.downloaded_bytes)s|%(progress.total_bytes)s|%(progress.total_bytes_estimate)s|%(progress.speed)s|%(info.format_id)s",
            "-f", "bv*+ba/b", "-S", "res,vcodec:h264,acodec:aac",
            "--merge-output-format", "mp4", "--remux-video", "mp4", "--concurrent-fragments", "8", "--fixup", "force",
            "-o", @"C:\dl\clip.%(ext)s", "--", "https://media.test/watch/1",
        }, a);
    }

    [Fact]
    public void Private_NoCacheDir_BeforeTheUrl()
    {
        var a = YtDlpArgs.Build(Spec() with { NoCache = true }).ToList();
        Assert.True(a.IndexOf("--no-cache-dir") is var i && i >= 0 && i < a.IndexOf("--"));
        var p = YtDlpArgs.Probe(new Uri("https://media.test/watch/1"), null, null, null, noCache: true).ToList();
        Assert.True(p.IndexOf("--no-cache-dir") is var j && j >= 0 && j < p.IndexOf("--"));
        Assert.DoesNotContain("--no-cache-dir", YtDlpArgs.Build(Spec()));
        Assert.DoesNotContain("--no-cache-dir", YtDlpArgs.Probe(new Uri("https://media.test/watch/1"), null, null, null));
    }

    [Fact]
    public void Build_WithHeight_UsesResCap()
    {
        var a = YtDlpArgs.Build(Spec(height: 720)).ToList();
        Assert.Equal("res:720,vcodec:h264,acodec:aac", a[a.IndexOf("-S") + 1]);
    }

    [Fact]
    public void Build_NeverReencodes()
    {
        var a = YtDlpArgs.Build(Spec(720, "UA", "c.txt", new Uri("https://page.test/"), @"C:\ff"));
        Assert.DoesNotContain(a, x => x.StartsWith("--recode-video") || x.StartsWith("--postprocessor-args") || x == "--ppa");
    }

    [Fact]
    public void Build_UrlIsLastAfterDoubleDash()
    {
        var a = YtDlpArgs.Build(Spec(target: "https://media.test/-x"));
        Assert.Equal("--", a[^2]);
        Assert.Equal("https://media.test/-x", a[^1]);
    }

    [Fact]
    public void Build_OmitsUnsetIdentityArgs()
    {
        var a = YtDlpArgs.Build(Spec());
        foreach (var o in new[] { "--user-agent", "--cookies", "--referer", "--ffmpeg-location" }) Assert.DoesNotContain(o, a);
    }

    [Fact]
    public void Build_IdentityArgsBeforeOutput()
    {
        var a = YtDlpArgs.Build(Spec(ua: "UA/1", cookies: @"C:\t\c.txt", referer: new Uri("https://page.test/p"), ffmpeg: @"C:\ff")).ToList();
        var o = a.IndexOf("-o");
        Assert.Equal(new[] { "--user-agent", "UA/1", "--cookies", @"C:\t\c.txt", "--referer", "https://page.test/p", "--ffmpeg-location", @"C:\ff" }, a.Skip(o - 8).Take(8));
    }

    [Fact]
    public void Build_EscapesPercentInOutputPath()
    {
        var a = YtDlpArgs.Build(Spec() with { Dir = @"C:\100% dl", OutputStem = "v" }).ToList();
        Assert.Equal(@"C:\100%% dl\v.%(ext)s", a[a.IndexOf("-o") + 1]);
    }

    [Fact]
    public void Probe_HasJsonAndIdentity()
    {
        var a = YtDlpArgs.Probe(new Uri("https://media.test/p"), new Uri("https://page.test/"), "UA/1", "c.txt");
        Assert.Contains("-J", a);
        Assert.Contains("--ignore-config", a);
        Assert.Contains("--no-playlist", a);
        Assert.Contains("--referer", a);
        Assert.Equal("https://media.test/p", a[^1]);
        Assert.Equal("--", a[^2]);
    }

    [Fact]
    public void YtDlpArgs_NoThumbnails()
    {
        var all = YtDlpArgs.Build(Spec(720, "UA", "c.txt", new Uri("https://page.test/"), @"C:\ff"))
            .Concat(YtDlpArgs.Probe(new Uri("https://media.test/watch/1"), null, null, null));
        Assert.DoesNotContain(all, x => x is "--write-thumbnail" or "--embed-thumbnail" or "--write-all-thumbnails");
    }
}
