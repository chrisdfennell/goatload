using System.Security.Cryptography;
using System.Text;

namespace Goatload.Core;

public static class AppPaths
{
    /// <summary>Set to a folder to run a second, separate Goatload (its own data, pipe and instance): the end-to-end tests do.</summary>
    public const string DataVariable = "GOATLOAD_DATA";

    private static string? Override => Environment.GetEnvironmentVariable(DataVariable) is { Length: > 0 } d ? Path.GetFullPath(d) : null;

    /// <summary>%LOCALAPPDATA%\Goatload (or <see cref="DataVariable"/>), created on first access.</summary>
    public static string Data
    {
        get
        {
            var dir = Override ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Goatload");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    /// <summary>"" for the normal Goatload; for a <see cref="DataVariable"/> one, a tag of its folder for its pipe and instance names.</summary>
    public static string InstanceSuffix => Override is { } d ? SuffixFor(d) : "";

    public static string SuffixFor(string dataDir) =>
        "-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(dataDir).ToLowerInvariant())))[..12];
}
