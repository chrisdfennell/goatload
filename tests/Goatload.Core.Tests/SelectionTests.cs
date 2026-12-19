using Goatload.Core.Store;
using Goatload.Core.Ui;

namespace Goatload.Core.Tests;

public sealed class SelectionTests
{
    private static DownloadRecord R(DownloadStatus s, string name = "a.zip", bool priv = false, long? total = 1024, long done = 0) =>
        new() { Url = "https://x.test/" + name, FileName = name, Dir = "C:\\D", Status = s, IsPrivate = priv, TotalBytes = total, DoneBytes = done };

    [Theory]
    [InlineData(DownloadStatus.Paused, true)]
    [InlineData(DownloadStatus.Failed, true)]
    [InlineData(DownloadStatus.Expired, true)]
    [InlineData(DownloadStatus.Queued, false)]
    [InlineData(DownloadStatus.Downloading, false)]
    [InlineData(DownloadStatus.Seeding, false)]
    [InlineData(DownloadStatus.Finished, false)]
    [InlineData(DownloadStatus.PickingFiles, false)]
    [InlineData(DownloadStatus.GettingInfo, true)] // a magnet's metadata fetch stays GettingInfo when paused
    public void Resume_is_for_stopped_unfinished_rows(DownloadStatus s, bool can) => Assert.Equal(can, Selection.CanResume(R(s)));

    [Theory]
    [InlineData(DownloadStatus.Queued, true)]
    [InlineData(DownloadStatus.Downloading, true)]
    [InlineData(DownloadStatus.Joining, true)]
    [InlineData(DownloadStatus.Seeding, true)]
    [InlineData(DownloadStatus.GettingInfo, true)]
    [InlineData(DownloadStatus.Paused, false)]
    [InlineData(DownloadStatus.Finished, false)]
    [InlineData(DownloadStatus.Failed, false)]
    public void Pause_is_for_running_and_waiting_rows(DownloadStatus s, bool can) => Assert.Equal(can, Selection.CanPause(R(s)));

    [Fact]
    public void Mark_private_is_for_stopped_public_rows()
    {
        Assert.True(Selection.CanMarkPrivate(R(DownloadStatus.Finished)));
        Assert.True(Selection.CanMarkPrivate(R(DownloadStatus.Paused)));
        Assert.False(Selection.CanMarkPrivate(R(DownloadStatus.Downloading)));
        Assert.False(Selection.CanMarkPrivate(R(DownloadStatus.Finished, priv: true)));
    }

    [Fact]
    public void An_action_is_on_when_one_selected_row_takes_it_and_skips_the_rest()
    {
        DownloadRecord[] picked = [R(DownloadStatus.Finished, "a"), R(DownloadStatus.Paused, "b"), R(DownloadStatus.Downloading, "c")];
        Assert.Equal(["b"], picked.Where(Selection.CanResume).Select(r => r.FileName));
        Assert.Equal(["c"], picked.Where(Selection.CanPause).Select(r => r.FileName));
        Assert.DoesNotContain(new[] { R(DownloadStatus.Finished) }, Selection.CanResume);
    }

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(0, 5, false)]
    [InlineData(2, 5, null)]
    [InlineData(5, 5, true)]
    public void Header_box_is_all_none_or_mixed(int selected, int visible, bool? expected) =>
        Assert.Equal(expected, Selection.HeaderCheck(selected, visible));

    [Fact]
    public void Summary_counts_and_sums_like_the_size_column()
    {
        // A size not known yet counts what's in so far.
        Assert.Equal("3 selected · 1.5 GB", Selection.Summary(
            [R(DownloadStatus.Finished, total: 1L << 30), R(DownloadStatus.Paused, total: 1L << 29), R(DownloadStatus.Paused, total: null, done: 0)]));
    }

    [Fact]
    public void Remove_question_names_public_rows_and_never_private_ones()
    {
        Assert.Equal("Remove this download?", Selection.RemoveTitle(1));
        Assert.Equal("Remove 5 downloads?", Selection.RemoveTitle(5));
        Assert.Equal("a.zip", Selection.RemoveDetail([R(DownloadStatus.Finished)]));
        Assert.Equal("A private download", Selection.RemoveDetail([R(DownloadStatus.Finished, "secret.mp4", priv: true)]));
        var priv = Selection.RemoveDetail([R(DownloadStatus.Finished, "s1.mp4", priv: true), R(DownloadStatus.Paused, "s2.mp4", priv: true)]);
        Assert.Equal("2 private downloads", priv);

        var many = Selection.RemoveDetail([.. Enumerable.Range(1, 9).Select(i => R(DownloadStatus.Finished, $"f{i}.zip"))]);
        Assert.Equal(string.Join(Environment.NewLine, "f1.zip", "f2.zip", "f3.zip", "f4.zip", "f5.zip", "f6.zip", "and 3 more"), many);
    }
}
