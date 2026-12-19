namespace Goatload.Core.Private;

public static class PrivateRules
{
    /// <summary>Private when asked for ("Download privately") or when any of the URLs is on the private list.</summary>
    public static bool DefaultPrivate(bool explicitPrivate, IReadOnlyList<string> sites, params Uri?[] urls) =>
        explicitPrivate || PrivateSites.AnyMatches(sites, urls);

    /// <summary>
    /// Private files go straight into the private folder (no category subfolders), even when it can't be reached:
    /// the manager makes it, or holds the download Paused until it can.
    /// </summary>
    public static string TargetDir(bool isPrivate, string privateFolder, string categoryFolder) =>
        isPrivate ? privateFolder : categoryFolder;
}
