using System.Text.Json;
using Goatload.Core.Store;

namespace Goatload.Core.Private;

public sealed record PrivateConfig(PinHash Pin, string Folder, List<string> Sites);

public sealed class PrivateVault(string dataDir)
{
    private const string Purpose = "Goatload.private";
    private string FilePath => Path.Combine(dataDir, "private.bin");

    public bool Exists => File.Exists(FilePath);

    public PrivateConfig? Load() =>
        Exists ? JsonSerializer.Deserialize<PrivateConfig>(Secrets.Unprotect(File.ReadAllBytes(FilePath), Purpose)) : null;

    public void Save(PrivateConfig c)
    {
        Directory.CreateDirectory(dataDir);
        var tmp = FilePath + ".tmp";
        File.WriteAllBytes(tmp, Secrets.Protect(JsonSerializer.SerializeToUtf8Bytes(c), Purpose));
        File.Move(tmp, FilePath, overwrite: true);
    }

    /// <summary>Forgot PIN: keeps the folder and sites, replaces the hash. Slow (PBKDF2): call off the UI thread.</summary>
    public void ResetPin(string newPin)
    {
        var c = Load() ?? throw new InvalidOperationException("Private mode isn't set up.");
        Save(c with { Pin = PinHash.Create(newPin) });
    }

    public static void PrepareFolder(string folder)
    {
        Directory.CreateDirectory(folder);
        File.SetAttributes(folder, File.GetAttributes(folder) | FileAttributes.Hidden);
    }
}

public static class PrivateFolderCheck
{
    /// <summary>Pure path comparison: true unless <paramref name="folder"/> is the downloads folder or inside it.</summary>
    public static bool IsOutside(string folder, string downloadsDir)
    {
        var f = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var d = Path.TrimEndingDirectorySeparator(Path.GetFullPath(downloadsDir));
        var under = Path.EndsInDirectorySeparator(d) ? d : d + Path.DirectorySeparatorChar; // a drive root keeps its "\"
        return !(f.Equals(d, StringComparison.OrdinalIgnoreCase) || f.StartsWith(under, StringComparison.OrdinalIgnoreCase));
    }

    private static IEnumerable<string> CategoryFolders(Settings s) => Enum.GetValues<Files.Category>().Select(s.FolderFor);

    /// <summary>Downloads, Goatload's download root, any category folder, or inside one: never a home for a private download.</summary>
    public static bool IsPublic(string folder, string downloadsDir, Settings s) =>
        !IsOutside(folder, downloadsDir) || !IsOutside(folder, s.DownloadRoot) || CategoryFolders(s).Any(c => !IsOutside(folder, c));

    /// <summary>Why <paramref name="folder"/> can't be the private folder with these settings, or null when it can.</summary>
    public static string? Problem(string folder, string downloadsDir, Settings s) =>
        !IsOutside(folder, downloadsDir) ? "Pick a private folder outside your Downloads folder."
        : !IsOutside(folder, s.DownloadRoot) ? "Pick a private folder outside Goatload's download folder."
        : CategoryFolders(s).Any(c => !IsOutside(folder, c)) ? "Pick a private folder outside every category folder."
        : CategoryFolders(s).Any(c => !IsOutside(c, folder)) ? "Pick a private folder that holds no category folder."
        : null;

    /// <summary>The folder's drive (or share) isn't there; a folder that just isn't made yet on a present drive is fine.</summary>
    public static bool DriveMissing(string folder) =>
        Path.GetPathRoot(folder) is not { Length: > 0 } root || !Directory.Exists(root);
}
