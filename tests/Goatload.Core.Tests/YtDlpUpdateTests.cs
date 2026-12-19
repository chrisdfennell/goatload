using Goatload.Core.Video;

namespace Goatload.Core.Tests;

public sealed class YtDlpUpdateTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);

    [Fact] public void IsDue_Null() => Assert.True(YtDlpUpdate.IsDue(null, Now));
    [Fact] public void IsDue_23h_False() => Assert.False(YtDlpUpdate.IsDue(Now.AddHours(-23), Now));
    [Fact] public void IsDue_24h_True() => Assert.True(YtDlpUpdate.IsDue(Now.AddHours(-24), Now));
    [Fact] public void IsDue_ClockWentBack_True() => Assert.True(YtDlpUpdate.IsDue(Now.AddDays(3), Now));

    [Fact]
    public void IsOurs_ToolsUnderBase_True() =>
        Assert.True(YtDlpUpdate.IsOurs(@"C:\Users\u\AppData\Local\Programs\Goatload\tools\yt-dlp\yt-dlp.exe", @"C:\Users\u\AppData\Local\Programs\Goatload\"));

    [Fact]
    public void IsOurs_PathCopy_False() =>
        Assert.False(YtDlpUpdate.IsOurs(@"C:\Users\u\AppData\Local\Microsoft\WinGet\Packages\yt-dlp\yt-dlp.exe", @"C:\Users\u\AppData\Local\Programs\Goatload\"));

    [Fact]
    public void IsOurs_LookalikeFolder_False() =>
        Assert.False(YtDlpUpdate.IsOurs(@"C:\Programs\Goatload\tools-old\yt-dlp.exe", @"C:\Programs\Goatload"));

    [Fact]
    public async Task RunAsync_MissingExe_False() =>
        Assert.False(await YtDlpUpdate.RunAsync(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "yt-dlp.exe")));
}
