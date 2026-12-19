using Goatload.Core.Video;

namespace Goatload.Core.Tests;

public sealed class YtDlpOutputTests
{
    [Fact]
    public void Tracker_SumsVideoAndAudio()
    {
        var t = new VideoProgressTracker();
        Assert.True(t.Feed("GL|1000|5000|NA|250.5|137"));
        Assert.True(t.Feed("GL|200|1000|NA|100.0|140"));
        Assert.Equal(1200, t.DoneBytes);
        Assert.Equal(6000, t.TotalBytes);
        Assert.Equal(100, t.SpeedBps);
    }

    [Fact]
    public void Tracker_LaterLineForSameFormatReplaces()
    {
        var t = new VideoProgressTracker();
        t.Feed("GL|1000|5000|NA|1|137");
        t.Feed("GL|3000|5000|NA|1|137");
        Assert.Equal(3000, t.DoneBytes);
    }

    [Fact]
    public void Tracker_UsesEstimateWhenTotalNA()
    {
        var t = new VideoProgressTracker();
        t.Feed("GL|10|NA|400.7|NA|hls-720");
        Assert.Equal(400, t.TotalBytes);
        Assert.Equal(0, t.SpeedBps);
    }

    [Fact]
    public void Tracker_NA_IsUnknown()
    {
        var t = new VideoProgressTracker();
        t.Feed("GL|1000|5000|NA|1|137");
        t.Feed("GL|10|NA|NA|NA|140");
        Assert.Equal(1010, t.DoneBytes);
        Assert.Null(t.TotalBytes);
    }

    [Fact]
    public void Tracker_DetectsJoining()
    {
        var t = new VideoProgressTracker();
        Assert.False(t.Joining);
        Assert.True(t.Feed("[Merger] Merging formats into \"C:\\dl\\clip.mp4\""));
        Assert.True(t.Joining);
        var u = new VideoProgressTracker();
        u.Feed("[FixupM3u8] Fixing MPEG-TS in MP4 container of \"x.mp4\"");
        Assert.True(u.Joining);
        var v = new VideoProgressTracker();
        v.Feed("[VideoRemuxer] Remuxing video from mkv to mp4");
        Assert.True(v.Joining);
    }

    [Fact]
    public void Tracker_Unsupported()
    {
        var t = new VideoProgressTracker();
        t.Feed("ERROR: Unsupported URL: http://x.test/");
        Assert.True(t.Unsupported);
        var u = new VideoProgressTracker();
        u.Feed("ERROR: [generic] Unable to download webpage: No video formats found");
        Assert.True(u.Unsupported);
    }

    [Fact]
    public void Tracker_KeepsLastError()
    {
        var t = new VideoProgressTracker();
        t.Feed("ERROR: first");
        t.Feed("[download] something");
        t.Feed("ERROR: second thing");
        Assert.Equal("second thing", t.LastError);
        Assert.False(t.Unsupported);
    }

    [Fact]
    public void Tracker_IgnoresNoise()
    {
        var t = new VideoProgressTracker();
        Assert.False(t.Feed("[info] clip: Downloading 1 format(s): 137+140"));
        Assert.False(t.Feed("GL|garbage"));
        Assert.Equal(0, t.DoneBytes);
    }
}
