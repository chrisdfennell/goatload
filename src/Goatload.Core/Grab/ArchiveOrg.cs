using System.Text.Json;

namespace Goatload.Core.Grab;

/// <param name="Prefix">A folder inside the item, with its trailing '/', or "" for all of it.</param>
public sealed record ArchiveItem(string Id, string Prefix);

/// <summary>archive.org items: their metadata API has every file's exact name, size and folder, so no page scraping.</summary>
public static class ArchiveOrg
{
    private static readonly string[] ExtraEndings = ["_meta.xml", "_files.xml", "_meta.sqlite", "_archive.torrent", "_reviews.xml", ".sqlite"];

    /// <summary>The item an archive.org /download/ or /details/ link is about; null for one file or any other link.</summary>
    public static ArchiveItem? Item(Uri u)
    {
        if (u.Host is not ("archive.org" or "www.archive.org")) return null;
        var parts = u.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || parts[1].Length == 0) return null;
        var id = Uri.UnescapeDataString(parts[1]);
        if (parts[0] == "details") return new ArchiveItem(id, "");
        if (parts[0] != "download") return null;
        if (parts.Length == 2) return new ArchiveItem(id, "");
        // /download/<id>/a/b/ is a folder of the item; /download/<id>/a/b.mp4 is one file.
        return u.AbsolutePath.EndsWith('/') ? new ArchiveItem(id, string.Join('/', parts[2..].Select(Uri.UnescapeDataString)) + "/") : null;
    }

    public static Uri MetadataUrl(string id) => new("https://archive.org/metadata/" + Uri.EscapeDataString(id));

    public static string FileUrl(string id, string name) =>
        "https://archive.org/download/" + Uri.EscapeDataString(id) + "/" + string.Join('/', name.Split('/').Select(Uri.EscapeDataString));

    public static GrabPage Parse(string id, string prefix, string json, int cap)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("files", out var files) || files.ValueKind != JsonValueKind.Array)
            throw new GrabException("archive.org has no item by that name, or it has no files.");

        var found = new List<(string Name, long? Size, bool Extra)>();
        foreach (var f in files.EnumerateArray())
        {
            if (Str(f, "name") is not { Length: > 0 } name || !name.StartsWith(prefix, StringComparison.Ordinal) || name.Length == prefix.Length) continue;
            long? size = f.TryGetProperty("size", out var s) && (s.ValueKind == JsonValueKind.Number ? s.TryGetInt64(out var n)
                : long.TryParse(s.GetString(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out n)) ? n : null;
            // Thumbnails ("JPEG Thumb", "Thumbnail", "Item Tile") are archive.org's own previews, not the item's files.
            var extra = Str(f, "source") == "metadata" || name == "__ia_thumb.jpg" || name.Contains(".thumbs/", StringComparison.Ordinal)
                || Str(f, "format") is { } format && (format.Contains("Thumb", StringComparison.OrdinalIgnoreCase) || format == "Item Tile")
                || ExtraEndings.Any(e => name.EndsWith(e, StringComparison.OrdinalIgnoreCase));
            found.Add((name, size, extra));
        }
        if (found.Count == 0) throw new GrabException("That archive.org item has no files to download.");

        var sorted = found.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).Take(cap)
            .Select((f, i) => new GrabFile(i + 1, FileUrl(id, f.Name), f.Name[prefix.Length..], f.Size, f.Extra)).ToList();
        var title = root.TryGetProperty("metadata", out var m) && m.ValueKind == JsonValueKind.Object && m.TryGetProperty("title", out var t)
            ? t.ValueKind == JsonValueKind.Array ? t.EnumerateArray().Select(x => x.ToString()).FirstOrDefault() : t.ToString()
            : null;
        return new GrabPage(id, string.IsNullOrWhiteSpace(title) ? id : title, sorted, found.Count > cap);
    }

    private static string? Str(JsonElement e, string key) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
