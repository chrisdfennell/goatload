using Goatload.Core.Files;
using Goatload.Core.Store;

namespace Goatload.Core.Private;

/// <summary>Texts the screen shows about downloads: a private download's never carry its name.</summary>
public static class Notices
{
    public static (string Title, string Body) Resuming(DownloadRecord r) =>
        r.IsPrivate ? ("Goatload", "Resuming download") : ("Resuming", r.FileName);

    public static (string Title, string Body) Finished(DownloadRecord r) =>
        r.IsPrivate ? ("Goatload", "Download finished") : ("Download finished", r.FileName);

    /// <summary>The tray tooltip: total speed of every job (private ones included), no names, no counts.</summary>
    public static string Tray(long totalSpeedBps) => "Goatload  ↓ " + Units.Speed(totalSpeedBps);

    /// <summary>
    /// The details log: the job's own notes plus only the aria2 lines that name its gid (aria2's output is shared by
    /// every job, private ones included). Nothing for a private job while locked.
    /// </summary>
    public static IEnumerable<string> LogLinesFor(DownloadRecord selected, IEnumerable<string> notes, IEnumerable<string> aria2Lines, string? gid, bool unlocked)
    {
        if (selected.IsPrivate && !unlocked) return [];
        var own = gid == null ? [] : aria2Lines.Where(l => l.Contains("GID#" + gid, StringComparison.OrdinalIgnoreCase));
        return notes.Concat(own);
    }
}
