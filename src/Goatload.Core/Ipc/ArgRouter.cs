using System.Text.RegularExpressions;

namespace Goatload.Core.Ipc;

public enum ArgKind { None, Magnet, TorrentFile, Quit, Tray }

/// <summary>Decides what a command line asks for. A relative .torrent path is only meaningful in the process it was typed in.</summary>
public static class ArgRouter
{
    private static readonly Regex Btih = new(@"[?&]xt=urn:bt(ih|mh):", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static (ArgKind Kind, string Value) Classify(string[] args)
    {
        if (args.Contains("--quit")) return (ArgKind.Quit, "");
        foreach (var a in args)
        {
            if (a.StartsWith("magnet:?", StringComparison.OrdinalIgnoreCase) && Btih.IsMatch(a)) return (ArgKind.Magnet, a);
            if (a.EndsWith(".torrent", StringComparison.OrdinalIgnoreCase) && File.Exists(a)) return (ArgKind.TorrentFile, a);
        }
        return args.Contains("--tray") ? (ArgKind.Tray, "") : (ArgKind.None, "");
    }

    /// <summary>Makes an existing .torrent path absolute before the args cross the pipe to another process.</summary>
    public static string[] Absolutize(string[] args) =>
        [.. args.Select(a => a.EndsWith(".torrent", StringComparison.OrdinalIgnoreCase) && File.Exists(a) ? Path.GetFullPath(a) : a)];
}
