using Goatload.Core.Files;
using Goatload.Core.Store;

namespace Goatload.Core.Tests;

public sealed class ViewsTests
{
    private static DownloadRecord R(DownloadStatus s, Category c = Category.Programs) =>
        new() { Url = "https://x.test/a", FileName = "a", Dir = "C:\\", Status = s, Category = c };

    [Fact] public void All_MatchesEverything() => Assert.True(Views.Matches(R(DownloadStatus.Failed), "All"));

    [Theory]
    [InlineData(DownloadStatus.Queued, true)]
    [InlineData(DownloadStatus.Downloading, true)]
    [InlineData(DownloadStatus.Paused, true)]
    [InlineData(DownloadStatus.Joining, true)]
    [InlineData(DownloadStatus.GettingInfo, true)]
    [InlineData(DownloadStatus.PickingFiles, true)]
    [InlineData(DownloadStatus.Seeding, false)]
    [InlineData(DownloadStatus.Finished, false)]
    [InlineData(DownloadStatus.Expired, false)]
    public void Downloading(DownloadStatus s, bool expected) => Assert.Equal(expected, Views.Matches(R(s), "Downloading"));

    [Theory]
    [InlineData(DownloadStatus.Finished, true)]
    [InlineData(DownloadStatus.Downloading, false)]
    public void Finished(DownloadStatus s, bool expected) => Assert.Equal(expected, Views.Matches(R(s), "Finished"));

    [Theory]
    [InlineData(DownloadStatus.Failed, true)]
    [InlineData(DownloadStatus.Expired, true)]
    [InlineData(DownloadStatus.Paused, false)]
    public void Failed(DownloadStatus s, bool expected) => Assert.Equal(expected, Views.Matches(R(s), "Failed"));

    [Fact]
    public void Seeding_And_Torrents()
    {
        Assert.True(Views.Matches(R(DownloadStatus.Seeding), "Seeding"));
        Assert.False(Views.Matches(R(DownloadStatus.Finished), "Seeding"));
        var t = R(DownloadStatus.Finished) with { Kind = DownloadKind.Torrent };
        Assert.True(Views.Matches(t, "Torrents"));
        Assert.False(Views.Matches(R(DownloadStatus.Finished), "Torrents"));
    }

    [Fact]
    public void Category_MatchesByName()
    {
        Assert.True(Views.Matches(R(DownloadStatus.Finished, Category.Video), "Video"));
        Assert.False(Views.Matches(R(DownloadStatus.Finished, Category.Music), "Video"));
    }

    [Fact] public void UnknownView_MatchesNothing() => Assert.False(Views.Matches(R(DownloadStatus.Queued), "Nope"));
}
