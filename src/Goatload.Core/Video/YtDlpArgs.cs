namespace Goatload.Core.Video;

public static class YtDlpArgs
{
    public const string ProgressPrefix = "GL|";

    public static IReadOnlyList<string> Build(VideoJobSpec s)
    {
        var sort = s.Height is int h ? $"res:{h},vcodec:h264,acodec:aac" : "res,vcodec:h264,acodec:aac";
        var a = new List<string>
        {
            // A user's own yt-dlp config must never leak in (same reason as aria2's --no-conf).
            "--ignore-config", "--newline", "--no-colors", "--no-playlist", "--no-mtime",
            "--progress-template", "download:" + ProgressPrefix + "%(progress.downloaded_bytes)s|%(progress.total_bytes)s|%(progress.total_bytes_estimate)s|%(progress.speed)s|%(info.format_id)s",
            "-f", "bv*+ba/b", "-S", sort,
            // Join and remux only; never re-encode.
            "--merge-output-format", "mp4", "--remux-video", "mp4", "--concurrent-fragments", "8",
            // A run killed mid-fixup leaves a finished-looking file; force makes the next run fix it again.
            "--fixup", "force",
        };
        Identity(a, s.Referer, s.UserAgent, s.CookieFile);
        if (s.FfmpegDir != null) a.AddRange(["--ffmpeg-location", s.FfmpegDir]);
        // Parts live in the work folder; the final name appears in Dir only after every post-processor ran.
        a.AddRange(["-P", "home:" + s.Dir, "-P", "temp:" + WorkDir(s.Dir, s.OutputStem),
            "-o", s.OutputStem.Replace("%", "%%") + ".%(ext)s", "--", s.Target.AbsoluteUri]);
        return a;
    }

    public static string WorkDir(string dir, string stem) => Path.Combine(dir, ".goatload", stem);

    public static IReadOnlyList<string> Probe(Uri target, Uri? referer, string? userAgent, string? cookieFile)
    {
        var a = new List<string> { "--ignore-config", "-J", "--no-playlist", "--no-colors" };
        Identity(a, referer, userAgent, cookieFile);
        a.AddRange(["--", target.AbsoluteUri]);
        return a;
    }

    private static void Identity(List<string> a, Uri? referer, string? userAgent, string? cookieFile)
    {
        if (userAgent != null) a.AddRange(["--user-agent", userAgent]);
        if (cookieFile != null) a.AddRange(["--cookies", cookieFile]);
        if (referer != null) a.AddRange(["--referer", referer.AbsoluteUri]);
    }
}
