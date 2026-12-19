namespace Goatload.Core;

public static class ToolPaths
{
    /// <summary>
    /// Looks for an engine exe in the app's tools folder, then the dev repo's tools folder, then PATH.
    /// </summary>
    public static string? Find(string exeName, string? baseDir = null)
    {
        baseDir ??= AppContext.BaseDirectory;

        var found = Search(Path.Combine(baseDir, "tools"), exeName);
        if (found != null) return found;

        for (var dir = new DirectoryInfo(baseDir); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Goatload.slnx")))
            {
                found = Search(Path.Combine(dir.FullName, "tools"), exeName);
                if (found != null) return found;
                break;
            }
        }

        foreach (var p in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(p.Trim('"'), exeName);
                if (File.Exists(candidate)) return candidate;
            }
            catch (ArgumentException) { } // a malformed PATH entry
        }
        return null;
    }

    private static string? Search(string toolsDir, string exeName) =>
        Directory.Exists(toolsDir)
            ? Directory.EnumerateFiles(toolsDir, exeName, SearchOption.AllDirectories).FirstOrDefault()
            : null;
}
