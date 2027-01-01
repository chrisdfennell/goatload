using Goatload.Core.Files;
using Goatload.Core.Video;

namespace Goatload.Core.Store;

public enum DownloadKind { File, Video, Torrent }

// Later milestones append values; stored as text so order never matters on disk.
public enum DownloadStatus { Queued, Downloading, Paused, Finished, Failed, Expired, Joining, GettingInfo, PickingFiles, Seeding }

public sealed record RequestHeaders(string? Cookie, string? Referer, string? UserAgent, IReadOnlyList<BrowserCookie>? CookieList = null);

/// <summary>Shape of the browser's <c>chrome.cookies.Cookie</c>; video jobs hand these to yt-dlp as a cookie file.</summary>
public sealed record BrowserCookie(string Domain, bool HostOnly, string Path, bool Secure, long? Expires, string Name, string Value);

public sealed record DownloadRecord
{
    public long Id { get; init; }
    public DownloadKind Kind { get; init; }
    public required string Url { get; init; }
    public string? FinalUrl { get; init; }
    public string? PageUrl { get; init; }
    public required string FileName { get; init; }
    public required string Dir { get; init; }
    public Category Category { get; init; }
    public DownloadStatus Status { get; init; }
    public long? TotalBytes { get; init; }
    public long DoneBytes { get; init; }
    public bool IsPrivate { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? FinishedAt { get; init; }
    public string? Error { get; init; }
    public RequestHeaders? Headers { get; init; }
    /// <summary>Video jobs: what the extension sniffed on the page, the fallback when yt-dlp doesn't know the site.</summary>
    public IReadOnlyList<SniffedStream>? Streams { get; init; }
    /// <summary>Video jobs: the height Chris picked; null = best available.</summary>
    public int? QualityHeight { get; init; }

    /// <summary>Torrents: lowercase hex info hash, the key that stops the same torrent being added twice.</summary>
    public string? InfoHash { get; init; }
    /// <summary>Torrents: the saved .torrent file.</summary>
    public string? TorrentFile { get; init; }
    /// <summary>Torrents: aria2's select-file value (1-based, comma list); null = all files.</summary>
    public string? SelectedFiles { get; init; }
    /// <summary>Torrents: bytes uploaded over all sessions; aria2 forgets them at restart.</summary>
    public long UploadedBytes { get; init; }

    /// <summary>Files: Chris agreed to a name without an ending, so the finished file gets none.</summary>
    public bool KeepName { get; init; }

    public string FullPath => Path.Combine(Dir, FileName);
}
