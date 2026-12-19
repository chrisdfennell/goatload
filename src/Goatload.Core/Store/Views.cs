using Goatload.Core.Files;

namespace Goatload.Core.Store;

public static class Views
{
    public static bool Matches(DownloadRecord r, string view) => view switch
    {
        "All" => true,
        "Downloading" => r.Status is DownloadStatus.Queued or DownloadStatus.Downloading or DownloadStatus.Paused or DownloadStatus.Joining,
        "Finished" => r.Status == DownloadStatus.Finished,
        "Failed" => r.Status is DownloadStatus.Failed or DownloadStatus.Expired,
        _ => Enum.TryParse<Category>(view, out var c) && Enum.IsDefined(c) && r.Category == c,
    };
}
