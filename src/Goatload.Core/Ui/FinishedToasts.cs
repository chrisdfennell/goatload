using Goatload.Core.Store;

namespace Goatload.Core.Ui;

/// <summary>
/// "Download finished" once per download, when it first reaches Seeding or Finished (files ready). Never again for
/// the same one: not when seeding stops, nor when a seed re-added after a restart passes through Queued, nor when a
/// paused seed is resumed. Whatever was already complete at startup never toasts.
/// </summary>
public sealed class FinishedToasts(IEnumerable<DownloadRecord> known)
{
    private readonly HashSet<long> _done = [.. known.Where(r => Done(r.Status) || r.TotalBytes > 0 && r.DoneBytes >= r.TotalBytes).Select(r => r.Id)];

    private static bool Done(DownloadStatus s) => s is DownloadStatus.Seeding or DownloadStatus.Finished;

    public bool ShouldNotify(DownloadRecord r) => Done(r.Status) && _done.Add(r.Id);
}
