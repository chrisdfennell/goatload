using System.Security.Cryptography;
using System.Text;

namespace Goatload.Integration.Tests;

/// <summary>
/// Test-only bencode writer: a private multi-file torrent with no announce, so aria2 never asks a tracker, DHT or
/// PEX; its only source is the web seed (url-list) on the local test server.
/// </summary>
public static class TorrentBuilder
{
    public static byte[] Build(string name, IReadOnlyList<(string path, byte[] data)> files, int pieceLength, Uri webSeed)
    {
        var all = files.SelectMany(f => f.data).ToArray();
        var pieces = new MemoryStream();
        for (var at = 0; at < all.Length; at += pieceLength)
            pieces.Write(SHA1.HashData(all.AsSpan(at, Math.Min(pieceLength, all.Length - at))));

        var info = new SortedDictionary<string, object>(StringComparer.Ordinal)
        {
            ["files"] = files.Select(f => (object)new SortedDictionary<string, object>(StringComparer.Ordinal)
            {
                ["length"] = (long)f.data.Length,
                ["path"] = f.path.Split('/').Cast<object>().ToList(),
            }).ToList(),
            ["name"] = name,
            ["piece length"] = (long)pieceLength,
            ["pieces"] = pieces.ToArray(),
            ["private"] = 1L,
        };
        var root = new SortedDictionary<string, object>(StringComparer.Ordinal) { ["info"] = info, ["url-list"] = webSeed.AbsoluteUri };
        var o = new MemoryStream();
        Write(o, root);
        return o.ToArray();
    }

    private static void Write(Stream o, object v)
    {
        void Ascii(string s) => o.Write(Encoding.ASCII.GetBytes(s));
        switch (v)
        {
            case long n: Ascii($"i{n}e"); break;
            case string s: Write(o, Encoding.UTF8.GetBytes(s)); break;
            case byte[] b: Ascii($"{b.Length}:"); o.Write(b); break;
            case List<object> list:
                Ascii("l");
                foreach (var x in list) Write(o, x);
                Ascii("e");
                break;
            case SortedDictionary<string, object> d:
                Ascii("d");
                foreach (var (k, x) in d) { Write(o, k); Write(o, x); }
                Ascii("e");
                break;
            default: throw new ArgumentException(v.GetType().Name);
        }
    }
}
