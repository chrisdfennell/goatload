using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Goatload.Core.Files;
using Goatload.Core.Store;

namespace Goatload.Core.Video;

/// <param name="Clicked">The one Chris picked (popup row, right-clicked video): the fallback whatever its kind.</param>
public sealed record SniffedStream(Uri Url, string Kind /* "hls" | "dash" | "file" */, long? Size, bool Clicked = false);

public sealed record VideoRequest(Uri PageUrl, string? Title, IReadOnlyList<SniffedStream> Streams, IReadOnlyList<BrowserCookie> Cookies, string? UserAgent, bool IsPrivate = false);

public abstract record VideoResult
{
    public sealed record Done(string Path) : VideoResult;
    public sealed record Failed(string Message) : VideoResult;
    public sealed record FallbackToFile(Uri Url, Uri Referer) : VideoResult;
    public sealed record Canceled : VideoResult;
}

/// <summary>One yt-dlp process per job: the page URL first, the sniffed stream when yt-dlp doesn't know the site.</summary>
public sealed class VideoJobRunner(string ytDlpPath, string? ffmpegDir, string tmpDir)
{
    public const string NotFound = "yt-dlp not found";
    private const string WorkStem = "video";

    /// <summary>
    /// Where yt-dlp writes a job's parts, under a short name (a long title twice in one path would pass MAX_PATH).
    /// The finished .mp4 is moved out to its real name, so that name never holds a half-joined file.
    /// </summary>
    public static string WorkDir(string dir, string stem) =>
        Path.Combine(dir, ".goatload", Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(stem.ToLowerInvariant())))[..16]);

    public async Task<VideoResult> RunAsync(VideoRequest r, string dir, string stem, int? height, Action<VideoProgressTracker> onProgress, CancellationToken ct)
    {
        if (!File.Exists(ytDlpPath)) return new VideoResult.Failed(NotFound);
        var work = WorkDir(dir, stem);
        var cookies = WriteCookies(r.Cookies);
        try
        {
            var (first, pageBytes) = await DownloadAsync(r.PageUrl, null);
            // Fall back when yt-dlp doesn't know the site, and also when it couldn't read the page at all
            // (a bot check, say) while the browser already played a stream from it.
            if (first is not VideoResult.Failed failed || (failed.Message != Unsupported && pageBytes > 0)) return first;
            var pageError = failed.Message == Unsupported ? null : failed.Message;

            var stream = Fallback(r.Streams);
            if (stream == null) return new VideoResult.Failed(pageError ?? "No video found on this page");
            if (stream.Kind == "file") return new VideoResult.FallbackToFile(stream.Url, r.PageUrl);
            var (second, _) = await DownloadAsync(stream.Url, r.PageUrl);
            return second is VideoResult.Failed { Message: Unsupported } ? new VideoResult.Failed(pageError ?? "No video formats found in the stream") : second;
        }
        finally { Delete(cookies); }

        async Task<(VideoResult, long)> DownloadAsync(Uri target, Uri? referer)
        {
            var tracker = new VideoProgressTracker();
            var parts = Directory.CreateDirectory(Path.GetDirectoryName(work)!);
            parts.Attributes |= FileAttributes.Hidden; // keep the parts folder out of Chris's way in Explorer
            var args = YtDlpArgs.Build(new VideoJobSpec(target, referer, WorkStem, work, height, r.UserAgent, cookies, ffmpegDir, r.IsPrivate));
            var exit = await ExecAsync(args, line =>
            {
                lock (tracker) { if (tracker.Feed(line)) onProgress(tracker); }
            }, null, ct);
            return (exit switch
            {
                null => new VideoResult.Canceled(),
                _ when tracker.Unsupported => new VideoResult.Failed(Unsupported),
                0 when File.Exists(Path.Combine(work, WorkStem + ".mp4")) => Finish(),
                0 => new VideoResult.Failed("yt-dlp finished without an .mp4"),
                -1 => new VideoResult.Failed(NotFound),
                _ => new VideoResult.Failed(tracker.LastError ?? $"yt-dlp stopped (exit code {exit})"),
            }, tracker.DoneBytes);
        }

        VideoResult Finish()
        {
            // Same volume, so this is a rename; never overwrite something that appeared under the name meanwhile.
            var final = Path.Combine(dir, FileNames.Unique(dir, stem + ".mp4", new HashSet<string>()));
            File.Move(Path.Combine(work, WorkStem + ".mp4"), final);
            try
            {
                if (Directory.Exists(work)) Directory.Delete(work, true);
                var parent = Path.GetDirectoryName(work)!;
                if (Directory.Exists(parent) && !Directory.EnumerateFileSystemEntries(parent).Any()) Directory.Delete(parent);
            }
            catch (IOException) { } // a leftover work folder is harmless
            return new VideoResult.Done(final);
        }
    }

    private const string Unsupported = "\0unsupported";

    /// <summary>Qualities for the catch box; never throws, at worst only "Best available".</summary>
    public async Task<IReadOnlyList<QualityOption>> ProbeAsync(VideoRequest r, CancellationToken ct)
    {
        IReadOnlyList<QualityOption> best = [YtDlpFormats.Best];
        if (!File.Exists(ytDlpPath)) return best;
        var cookies = WriteCookies(r.Cookies);
        try
        {
            var json = await ProbeOneAsync(r.PageUrl, null);
            // Same rule as the download: no answer from the page means ask the stream.
            if (json == null && Fallback(r.Streams) is { Kind: "hls" or "dash" } stream) json = await ProbeOneAsync(stream.Url, r.PageUrl);
            return json == null ? best : YtDlpFormats.Parse(json);
        }
        finally { Delete(cookies); }

        async Task<string?> ProbeOneAsync(Uri target, Uri? referer)
        {
            // 20 s per yt-dlp run, not for both: page plus stream fallback can need two slow starts.
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            var stdout = new StringBuilder();
            var exit = await ExecAsync(YtDlpArgs.Probe(target, referer, r.UserAgent, cookies, r.IsPrivate),
                _ => { }, line => { lock (stdout) stdout.Append(line); }, timeout.Token);
            return exit == 0 ? stdout.ToString() : null;
        }
    }

    private static SniffedStream? Fallback(IReadOnlyList<SniffedStream> streams) =>
        streams.FirstOrDefault(s => s.Clicked)
        ?? streams.FirstOrDefault(s => s.Kind == "hls")
        ?? streams.FirstOrDefault(s => s.Kind == "dash")
        ?? streams.Where(s => s.Kind == "file").OrderByDescending(s => s.Size ?? -1).FirstOrDefault();

    /// <summary>Runs yt-dlp; null = canceled (process tree killed), -1 = couldn't start.</summary>
    private async Task<int?> ExecAsync(IReadOnlyList<string> args, Action<string> onErrLine, Action<string>? onOutLine, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(ytDlpPath)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        foreach (var a in args) psi.ArgumentList.Add(a);

        Process p;
        try { p = Process.Start(psi)!; }
        catch (Win32Exception) { return -1; }
        using (p)
        {
            ChildJob.Add(p); // yt-dlp and its ffmpeg never outlive Goatload, even after a crash
            using var reg = ct.Register(() => { try { p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } });
            var outTask = PumpAsync(p.StandardOutput, onOutLine ?? onErrLine);
            var errTask = PumpAsync(p.StandardError, onErrLine);
            await p.WaitForExitAsync(CancellationToken.None);
            await Task.WhenAll(outTask, errTask);
            // Canceled after a clean exit is a finished job: its file must be kept, not dropped with the work folder.
            return ct.IsCancellationRequested && p.ExitCode != 0 ? null : p.ExitCode;
        }
    }

    private static async Task PumpAsync(StreamReader reader, Action<string> onLine)
    {
        while (await reader.ReadLineAsync() is { } line) onLine(line);
    }

    private string? WriteCookies(IReadOnlyList<BrowserCookie> cookies)
    {
        if (cookies.Count == 0) return null;
        Directory.CreateDirectory(tmpDir);
        var file = Path.Combine(tmpDir, Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(file, NetscapeCookies.Format(cookies));
        return file;
    }

    private static void Delete(string? file)
    {
        if (file == null) return;
        try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
