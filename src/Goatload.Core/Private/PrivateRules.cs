namespace Goatload.Core.Private;

public static class PrivateRules
{
    /// <summary>Private when asked for ("Download privately") or when any of the URLs is on the private list.</summary>
    public static bool DefaultPrivate(bool explicitPrivate, IReadOnlyList<string> sites, params Uri?[] urls) =>
        explicitPrivate || PrivateSites.AnyMatches(sites, urls);

    /// <summary>Private files go straight into the private folder (no category subfolders), made and hidden first.</summary>
    public static string TargetDir(bool isPrivate, string privateFolder, string categoryFolder)
    {
        if (!isPrivate) return categoryFolder;
        PrivateVault.PrepareFolder(privateFolder);
        return privateFolder;
    }
}
