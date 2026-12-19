namespace Goatload.Core.Video;

public sealed record VideoJobSpec(Uri Target, Uri? Referer, string OutputStem, string Dir, int? Height, string? UserAgent, string? CookieFile, string? FfmpegDir, bool NoCache = false);
