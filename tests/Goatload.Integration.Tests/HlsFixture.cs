using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Goatload.Core;

namespace Goatload.Integration.Tests;

/// <summary>A 6 s HLS stream (720p and 360p variants) made locally with ffmpeg once per test run. Missing tools fail, never skip.</summary>
public static class HlsFixture
{
    private static readonly Lazy<Task<string>> Folder = new(BuildAsync);

    public static string YtDlp => ToolPaths.Find("yt-dlp.exe") ?? throw new InvalidOperationException("yt-dlp.exe not found: run scripts/get-tools.ps1");
    public static string Ffmpeg => ToolPaths.Find("ffmpeg.exe") ?? throw new InvalidOperationException("ffmpeg.exe not found: run scripts/get-tools.ps1");
    public static string FfmpegDir => Path.GetDirectoryName(Ffmpeg)!;
    public static string Ffprobe => Path.Combine(FfmpegDir, "ffprobe.exe");

    public static Task<string> FolderAsync() => Folder.Value;

    private static async Task<string> BuildAsync()
    {
        var dir = Path.Combine(Path.GetTempPath(), "goatload-hls-" + Guid.NewGuid().ToString("N"));
        foreach (var (size, name) in new[] { ("1280x720", "v720"), ("640x360", "v360") })
        {
            Directory.CreateDirectory(Path.Combine(dir, name));
            // -g 50: a keyframe every 2 s so -hls_time 2 really gives three segments.
            await RunAsync(Ffmpeg, "-v", "error", "-y", "-f", "lavfi", "-i", $"testsrc=duration=6:size={size}:rate=25",
                "-f", "lavfi", "-i", "sine=duration=6", "-c:v", "libx264", "-g", "50", "-c:a", "aac",
                "-hls_time", "2", "-hls_playlist_type", "vod", Path.Combine(dir, name, "index.m3u8"));
        }
        await File.WriteAllTextAsync(Path.Combine(dir, "master.m3u8"),
            "#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=2000000,RESOLUTION=1280x720\nv720/index.m3u8\n" +
            "#EXT-X-STREAM-INF:BANDWIDTH=800000,RESOLUTION=640x360\nv360/index.m3u8\n");
        return dir;
    }

    public sealed record Probed(string? VideoCodec, string? AudioCodec, double Duration, int Height, string Format);

    public static async Task<Probed> ProbeAsync(string file)
    {
        var json = await RunAsync(Ffprobe, "-v", "error", "-print_format", "json", "-show_streams", "-show_format", file);
        using var doc = JsonDocument.Parse(json);
        string? v = null, a = null; var h = 0;
        foreach (var s in doc.RootElement.GetProperty("streams").EnumerateArray())
        {
            var type = s.GetProperty("codec_type").GetString();
            if (type == "video") { v = s.GetProperty("codec_name").GetString(); h = s.GetProperty("height").GetInt32(); }
            if (type == "audio") a = s.GetProperty("codec_name").GetString();
        }
        var fmt = doc.RootElement.GetProperty("format");
        return new Probed(v, a, double.Parse(fmt.GetProperty("duration").GetString()!, CultureInfo.InvariantCulture), h, fmt.GetProperty("format_name").GetString()!);
    }

    private static async Task<string> RunAsync(string exe, params string[] args)
    {
        var psi = new ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var x in args) psi.ArgumentList.Add(x);
        using var p = Process.Start(psi)!;
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        var read = Task.WhenAll(ProcessPipes.ReadLinesAsync(p.StandardOutput, l => stdout.AppendLine(l)),
            ProcessPipes.ReadLinesAsync(p.StandardError, l => stderr.AppendLine(l)));
        await p.WaitForExitAsync();
        await read;
        if (p.ExitCode != 0) throw new InvalidOperationException($"{Path.GetFileName(exe)} failed: {stderr}");
        return stdout.ToString();
    }
}
