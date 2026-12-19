using Goatload.Core.Files;
using Goatload.Core.Store;

namespace Goatload.Core.Ui;

/// <summary>
/// The main window's selected rows: which ones each action takes (an action is on when at least one does, and skips
/// the others), the header box, and the words for the details pane and the remove question.
/// </summary>
public static class Selection
{
    /// <summary>Names listed in the remove question before "and N more".</summary>
    public const int NamesShown = 6;

    // A magnet fetching its metadata stays GettingInfo whether its aria2 job is paused or not, so it takes both.
    public static bool CanResume(DownloadRecord r) =>
        r.Status is DownloadStatus.Paused or DownloadStatus.Failed or DownloadStatus.Expired or DownloadStatus.GettingInfo;

    /// <summary>The ones <see cref="Downloads.DownloadManager.PauseAsync"/> turns into Paused, and a magnet fetching its metadata.</summary>
    public static bool CanPause(DownloadRecord r) =>
        r.Status is DownloadStatus.Queued or DownloadStatus.Downloading or DownloadStatus.Joining or DownloadStatus.Seeding or DownloadStatus.GettingInfo;

    /// <summary>The ones <see cref="Downloads.DownloadManager.MarkPrivateAsync"/> takes.</summary>
    public static bool CanMarkPrivate(DownloadRecord r) => !r.IsPrivate
        && r.Status is DownloadStatus.Finished or DownloadStatus.Paused or DownloadStatus.Queued or DownloadStatus.Failed or DownloadStatus.Expired;

    /// <summary>The list's header box: ticked when every row in view is selected, empty when none is, a dash in between.</summary>
    public static bool? HeaderCheck(int selected, int visible) => selected == 0 ? false : selected >= visible ? true : null;

    /// <summary>"5 selected · 1.2 GB": the details pane while several rows are selected.</summary>
    public static string Summary(IReadOnlyCollection<DownloadRecord> rows) =>
        $"{rows.Count} selected · {Units.Size(rows.Sum(r => r.TotalBytes ?? r.DoneBytes))}";

    public static string RemoveTitle(int count) => count == 1 ? "Remove this download?" : $"Remove {count} downloads?";

    /// <summary>What the remove question lists: public names (the first few), private ones only as a count.</summary>
    public static string RemoveDetail(IReadOnlyList<DownloadRecord> rows)
    {
        if (rows.Count == 1) return rows[0].IsPrivate ? "A private download" : rows[0].FileName;
        var names = rows.Where(r => !r.IsPrivate).Select(r => r.FileName).ToList();
        var hidden = rows.Count - names.Count;
        var lines = names.Take(NamesShown).ToList();
        if (names.Count > NamesShown) lines.Add($"and {names.Count - NamesShown} more");
        if (hidden > 0) lines.Add(hidden == 1 ? "1 private download" : $"{hidden} private downloads");
        return string.Join(Environment.NewLine, lines);
    }
}
