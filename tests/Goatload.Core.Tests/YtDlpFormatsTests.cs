using Goatload.Core.Video;

namespace Goatload.Core.Tests;

public sealed class YtDlpFormatsTests
{
    private static string Fixture() => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "formats.json"));

    [Fact]
    public void Formats_HeightsDescending_WithBestFirst()
    {
        var q = YtDlpFormats.Parse(Fixture());
        Assert.Equal(new int?[] { null, 1080, 720, 360 }, q.Select(x => x.Height));
        Assert.Equal("Best available", q[0].Label);
        Assert.Null(q[0].ApproxBytes);
        // largest video at that height + largest audio-only (3 000 000)
        Assert.Equal(1_203_000_000, q[1].ApproxBytes);
        Assert.Equal(63_000_000, q[2].ApproxBytes);
        Assert.Equal("1080p · 1.1 GB", q[1].Label);
        Assert.StartsWith("720p · ", q[2].Label);
        Assert.StartsWith("360p · ", q[3].Label);
    }

    [Fact]
    public void Formats_SizeUnknown_LabelWithoutSize()
    {
        var q = YtDlpFormats.Parse("""{"formats":[{"format_id":"0","vcodec":"avc1","height":720},{"format_id":"1","vcodec":"avc1","height":360,"filesize":10}]}""");
        Assert.Equal("720p", q[1].Label);
        Assert.Null(q[1].ApproxBytes);
    }

    [Fact]
    public void Formats_MuxedWithoutAudioOnly_UsesVideoSize()
    {
        // HLS variants carry their own audio; no audio-only format exists.
        var q = YtDlpFormats.Parse("""{"formats":[{"format_id":"0","height":720,"filesize_approx":2048}]}""");
        Assert.Equal(2048, q[1].ApproxBytes);
    }

    [Fact]
    public void Formats_AudioOnlyIgnoredAsHeight()
    {
        var q = YtDlpFormats.Parse("""{"formats":[{"format_id":"a","vcodec":"none","acodec":"aac","height":0},{"format_id":"v","vcodec":"avc1","height":480}]}""");
        Assert.Equal(new int?[] { null, 480 }, q.Select(x => x.Height));
    }

    [Fact]
    public void Formats_BadJson_BestOnly()
    {
        Assert.Single(YtDlpFormats.Parse("not json"));
        Assert.Single(YtDlpFormats.Parse("{}"));
    }
}
