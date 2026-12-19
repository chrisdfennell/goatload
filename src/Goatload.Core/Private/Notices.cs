using Goatload.Core.Store;

namespace Goatload.Core.Private;

/// <summary>Toast texts: a private download's never carry its name.</summary>
public static class Notices
{
    public static (string Title, string Body) Resuming(DownloadRecord r) =>
        r.IsPrivate ? ("Goatload", "Resuming download") : ("Resuming", r.FileName);
}
