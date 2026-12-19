namespace Goatload.Core.Torrents;

public static class Magnet
{
    /// <summary>
    /// The btih info hash (lower-case hex) and dn display name of a magnet link; null when it has no v1 info hash.
    /// Read before anything is added, so a magnet clicked twice finds the first one.
    /// </summary>
    public static (string Hash, string? Name)? Parse(string magnet)
    {
        if (!magnet.StartsWith("magnet:?", StringComparison.OrdinalIgnoreCase)) return null;
        string? hash = null, name = null;
        foreach (var part in magnet[8..].Split('&'))
        {
            var kv = part.Split('=', 2);
            if (kv.Length != 2) continue;
            var value = Uri.UnescapeDataString(kv[1].Replace('+', ' '));
            if (kv[0].Equals("dn", StringComparison.OrdinalIgnoreCase)) name = value;
            // "xt" or numbered "xt.1"; only BitTorrent v1 hashes are known to aria2.
            else if (kv[0].StartsWith("xt", StringComparison.OrdinalIgnoreCase) && value.StartsWith("urn:btih:", StringComparison.OrdinalIgnoreCase))
                hash ??= Hex(value[9..]);
        }
        return hash == null ? null : (hash, string.IsNullOrWhiteSpace(name) ? null : name);
    }

    private static string? Hex(string h)
    {
        if (h.Length == 40) return h.All(Uri.IsHexDigit) ? h.ToLowerInvariant() : null;
        if (h.Length != 32) return null;
        // RFC 4648 base32: 32 chars x 5 bits = the 20-byte hash.
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var bytes = new byte[20];
        int bits = 0, acc = 0, n = 0;
        foreach (var c in h.ToUpperInvariant())
        {
            var v = alphabet.IndexOf(c);
            if (v < 0) return null;
            acc = (acc << 5) | v;
            bits += 5;
            if (bits >= 8) { bytes[n++] = (byte)(acc >> (bits - 8)); bits -= 8; }
        }
        return Convert.ToHexStringLower(bytes);
    }
}
