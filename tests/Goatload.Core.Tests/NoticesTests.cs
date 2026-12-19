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
}
