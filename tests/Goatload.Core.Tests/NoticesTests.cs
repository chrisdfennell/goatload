using Goatload.Core.Private;
using Goatload.Core.Store;

namespace Goatload.Core.Tests;

public sealed class NoticesTests
{
    private static DownloadRecord Rec(bool isPrivate) => new() { Url = "https://example.com/clip.mp4", FileName = "clip.mp4", Dir = @"C:\dl", IsPrivate = isPrivate };

    [Fact]
    public void Resuming_Private_IsNameless()
    {
        var (title, body) = Notices.Resuming(Rec(true));
        Assert.DoesNotContain("clip", title + body);
        Assert.Equal(("Goatload", "Resuming download"), (title, body));
    }

    [Fact]
    public void Resuming_Public_HasName() => Assert.Equal(("Resuming", "clip.mp4"), Notices.Resuming(Rec(false)));

    [Fact]
    public void Finished_Private_IsNameless()
    {
        var (title, body) = Notices.Finished(Rec(true));
        Assert.DoesNotContain("clip", title + body);
        Assert.Equal(("Goatload", "Download finished"), (title, body));
    }

    [Fact]
    public void Finished_Public_HasName() => Assert.Equal(("Download finished", "clip.mp4"), Notices.Finished(Rec(false)));

    [Fact]
    public void Tray_SpeedOnly() => Assert.Equal("Goatload  \u2193 29.6 MB/s", Notices.Tray(31_000_000));

    private static readonly string[] Aria2Lines =
    [
        "12/19 10:00:00 [NOTICE] Download complete: C:\\dl\\other.zip",
        "12/19 10:00:01 [NOTICE] Download GID#aaaa000000000001 not complete: C:\\dl\\clip.mp4",
        "12/19 10:00:02 [NOTICE] Download GID#bbbb000000000002 not complete: C:\\secret\\hidden.mp4",
    ];

    [Fact]
    public void LogLines_FilteredByGid()
    {
        var lines = Notices.LogLinesFor(Rec(false), ["progress record was lost, restarted"], Aria2Lines, "aaaa000000000001", unlocked: false).ToList();
        Assert.Equal(["progress record was lost, restarted", Aria2Lines[1]], lines);
        Assert.Empty(Notices.LogLinesFor(Rec(false), [], Aria2Lines, null, unlocked: false));
    }

    [Fact]
    public void LogLines_PrivateLocked_Empty()
    {
        Assert.Empty(Notices.LogLinesFor(Rec(true), ["a note"], Aria2Lines, "bbbb000000000002", unlocked: false));
        Assert.Equal(2, Notices.LogLinesFor(Rec(true), ["a note"], Aria2Lines, "bbbb000000000002", unlocked: true).Count());
    }
}
