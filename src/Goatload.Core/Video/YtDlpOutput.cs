using System.Globalization;

namespace Goatload.Core.Video;

/// <summary>Reads yt-dlp's output lines (our <c>GL|</c> progress template plus its own log lines).</summary>
public sealed class VideoProgressTracker
{
    private readonly Dictionary<string, (long Done, long? Total)> _formats = new();

    public long DoneBytes { get; private set; }
    public long? TotalBytes { get; private set; }
    public long SpeedBps { get; private set; }
    public bool Joining { get; private set; }
    public string? LastError { get; private set; }
    public bool Unsupported { get; private set; }

    public bool Feed(string line)
    {
        if (line.StartsWith(YtDlpArgs.ProgressPrefix, StringComparison.Ordinal))
        {
            var p = line.Split('|');
            if (p.Length < 6 || Num(p[1]) is not long done) return false;
            _formats[p[5]] = (done, Num(p[2]) ?? Num(p[3]));
            SpeedBps = Num(p[4]) ?? 0;
            DoneBytes = _formats.Values.Sum(f => f.Done);
            TotalBytes = _formats.Values.Any(f => f.Total == null) ? null : _formats.Values.Sum(f => f.Total!.Value);
            return true;
        }
        if (line.StartsWith("[Merger]") || line.StartsWith("[VideoRemuxer]") || line.StartsWith("[FixupM3u8]"))
        {
            var changed = !Joining;
            Joining = true;
            return changed;
        }
        var e = line.IndexOf("ERROR: ", StringComparison.Ordinal);
        if (e >= 0)
        {
            LastError = line[(e + 7)..].Trim();
            if (LastError.Contains("Unsupported URL") || LastError.Contains("No video formats found")) Unsupported = true;
            return true;
        }
        return false;
    }

    private static long? Num(string s) =>
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && d >= 0 ? (long)d : null;
}
