using Goatload.Core.Files;

namespace Goatload.Core.Grab;

/// <summary>A file a page links to.</summary>
/// <param name="Index">Its place in the whole list, from 1, extras included, so a number means the same file whatever is shown.</param>
/// <param name="Url">The link, escaped, ready for aria2.</param>
/// <param name="Path">Where it lands under the grab's folder, with '/' between subfolders.</param>
/// <param name="Extra">archive.org's own files about the item: hidden unless asked for.</param>
public sealed record GrabFile(int Index, string Url, string Path, long? Size, bool Extra = false)
{
    private static readonly HashSet<string> JunkTypes = new(StringComparer.OrdinalIgnoreCase)
        { "md5", "sha1", "sha256", "sha512", "sig", "asc", "sfv", "ico", "css", "js" };

    public string Name => Path[(Path.LastIndexOf('/') + 1)..];
    /// <summary>The extension, lower case, no dot ("tar.gz" counts as one).</summary>
    public string Type => FileNames.Extension(Name).TrimStart('.').ToLowerInvariant();
    /// <summary>Checksums, signatures and bits of web pages: listed, but not ticked.</summary>
    public bool Junk => JunkTypes.Contains(Type);
}

/// <param name="Folder">The folder name for the grab: the archive.org identifier, or the page's last folder.</param>
/// <param name="Capped">There were more than <see cref="Grabber.MaxFiles"/> links; only the first ones are listed.</param>
public sealed record GrabPage(string Folder, string Title, IReadOnlyList<GrabFile> Files, bool Capped);

/// <summary>Why a page couldn't be read; the message is meant for the person as is.</summary>
public sealed class GrabException(string message) : Exception(message);
