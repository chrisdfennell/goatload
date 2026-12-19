namespace Goatload.Core;

public static class AppPaths
{
    /// <summary>%LOCALAPPDATA%\Goatload, created on first access.</summary>
    public static string Data
    {
        get
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Goatload");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }
}
