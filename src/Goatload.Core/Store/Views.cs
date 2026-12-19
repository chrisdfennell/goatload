using Goatload.Core.Files;

namespace Goatload.Core.Store;

public static class Views
{
    public static bool Matches(DownloadRecord r, string view) => view switch
    {
        "All" => true,
        "Downloading" => r.Status is DownloadStatus.Queued or DownloadStatus.Downloading or DownloadStatus.Paused or DownloadStatus.Joining or DownloadStatus.GettingInfo or DownloadStatus.PickingFiles,
        "Seeding" => r.Status == DownloadStatus.Seeding,
        "Torrents" => r.Kind == DownloadKind.Torrent, // before the Category fallback: Category.Torrents is a different thing
        "Finished" => r.Status == DownloadStatus.Finished,
        "Failed" => r.Status is DownloadStatus.Failed or DownloadStatus.Expired,
        _ => Enum.TryParse<Category>(view, out var c) && Enum.IsDefined(c) && r.Category == c,
    };

    /// <summary>The list's gate: private records show only in "Private" while unlocked, public ones never there.</summary>
    public static bool Visible(DownloadRecord r, string view, bool unlocked) =>
        r.IsPrivate ? view == "Private" && unlocked : view != "Private" && Matches(r, view);
}
