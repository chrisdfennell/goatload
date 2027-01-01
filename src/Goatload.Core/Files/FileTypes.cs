using System.Text;

namespace Goatload.Core.Files;

/// <summary>The extension that goes with a content type or a file's first bytes, for files that come without one.</summary>
public static class FileTypes
{
    // No text/plain or text/html: servers send those for anything.
    private static readonly Dictionary<string, string> ByContentType = new(StringComparer.OrdinalIgnoreCase)
    {
        ["application/zip"] = ".zip", ["application/x-zip-compressed"] = ".zip", ["application/x-zip"] = ".zip",
        ["application/vnd.rar"] = ".rar", ["application/x-rar-compressed"] = ".rar", ["application/x-rar"] = ".rar",
        ["application/x-7z-compressed"] = ".7z", ["application/gzip"] = ".gz", ["application/x-gzip"] = ".gz",
        ["application/x-tar"] = ".tar", ["application/x-xz"] = ".xz", ["application/x-bzip2"] = ".bz2", ["application/zstd"] = ".zst",
        ["application/pdf"] = ".pdf", ["application/epub+zip"] = ".epub", ["application/rtf"] = ".rtf", ["text/csv"] = ".csv",
        ["application/msword"] = ".doc", ["application/vnd.ms-excel"] = ".xls", ["application/vnd.ms-powerpoint"] = ".ppt",
        ["application/vnd.openxmlformats-officedocument.wordprocessingml.document"] = ".docx",
        ["application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"] = ".xlsx",
        ["application/vnd.openxmlformats-officedocument.presentationml.presentation"] = ".pptx",
        ["image/png"] = ".png", ["image/jpeg"] = ".jpg", ["image/gif"] = ".gif", ["image/webp"] = ".webp",
        ["video/mp4"] = ".mp4", ["video/webm"] = ".webm", ["video/x-matroska"] = ".mkv", ["video/quicktime"] = ".mov",
        ["video/x-msvideo"] = ".avi", ["audio/mpeg"] = ".mp3", ["audio/flac"] = ".flac", ["audio/ogg"] = ".ogg",
        ["audio/wav"] = ".wav", ["audio/x-wav"] = ".wav", ["audio/mp4"] = ".m4a",
        ["application/x-bittorrent"] = ".torrent", ["application/x-iso9660-image"] = ".iso",
        // Programs only because the server itself says so; FromBytes never answers one.
        ["application/x-msdownload"] = ".exe", ["application/vnd.microsoft.portable-executable"] = ".exe", ["application/x-msi"] = ".msi",
    };

    public static string? FromContentType(string? type) =>
        type != null && ByContentType.TryGetValue(type.Split(';')[0].Trim(), out var ext) ? ext : null;

    public static string? FromFile(string path)
    {
        using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var head = new byte[64];
        return FromBytes(head.AsSpan(0, f.ReadAtLeast(head, head.Length, throwOnEndOfStream: false)));
    }

    /// <summary>Null for content it doesn't know and for programs (exe, msi): bytes alone never make a file runnable.</summary>
    public static string? FromBytes(ReadOnlySpan<byte> b)
    {
        if (b.StartsWith("PK\u0003\u0004"u8)) return b.Length > 30 && b[30..].StartsWith("mimetypeapplication/epub+zip"u8) ? ".epub" : ".zip";
        if (b.StartsWith("PK\u0005\u0006"u8)) return ".zip"; // an empty one
        if (b.StartsWith("Rar!\u001a\u0007"u8)) return ".rar";
        if (b.StartsWith((ReadOnlySpan<byte>)[0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C])) return ".7z";
        if (b.StartsWith("%PDF-"u8)) return ".pdf";
        if (b.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A])) return ".png";
        if (b.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF])) return ".jpg";
        if (b.StartsWith("GIF8"u8)) return ".gif";
        if (b.StartsWith((ReadOnlySpan<byte>)[0x1F, 0x8B, 0x08])) return ".gz";
        if (b.StartsWith((ReadOnlySpan<byte>)[0xFD, 0x37, 0x7A, 0x58, 0x5A, 0x00])) return ".xz";
        if (b.StartsWith((ReadOnlySpan<byte>)[0x28, 0xB5, 0x2F, 0xFD])) return ".zst";
        if (b.StartsWith("BZh"u8) && b.Length > 9 && b[4..].StartsWith("1AY&SY"u8)) return ".bz2";
        if (b.StartsWith("fLaC"u8)) return ".flac";
        if (b.StartsWith("OggS"u8)) return ".ogg";
        if (b.StartsWith("ID3"u8)) return ".mp3";
        if (b.StartsWith((ReadOnlySpan<byte>)[0x1A, 0x45, 0xDF, 0xA3])) return b.IndexOf("webm"u8) >= 0 ? ".webm" : ".mkv";
        if (b.Length < 12) return null;
        var kind = Encoding.Latin1.GetString(b.Slice(8, 4));
        if (b.StartsWith("RIFF"u8)) return kind switch { "WEBP" => ".webp", "WAVE" => ".wav", "AVI " => ".avi", _ => null };
        if (!b[4..].StartsWith("ftyp"u8)) return null;
        return kind switch
        {
            "qt  " => ".mov",
            "M4A " or "M4B " => ".m4a",
            "M4V " => ".m4v",
            "isom" or "iso2" or "iso4" or "iso5" or "iso6" or "mp41" or "mp42" or "avc1" or "dash" or "MSNV" => ".mp4",
            _ => null, // pictures (heic, avif) and others use the same box
        };
    }
}
