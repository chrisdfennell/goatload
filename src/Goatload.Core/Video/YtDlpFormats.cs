using System.Text.Json;
using Goatload.Core.Files;

namespace Goatload.Core.Video;

public sealed record QualityOption(int? Height, long? ApproxBytes, string Label);

public static class YtDlpFormats
{
    public static readonly QualityOption Best = new(null, null, "Best available");

    /// <summary>One option per video height in yt-dlp's <c>-J</c> output, highest first, after "Best available".</summary>
    public static IReadOnlyList<QualityOption> Parse(string json)
    {
        var list = new List<QualityOption> { Best };
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("formats", out var formats) || formats.ValueKind != JsonValueKind.Array) return list;

            var video = new List<(int Height, long? Size)>();
            long? audio = null; var audioKnown = true; var anyAudio = false;
            foreach (var f in formats.EnumerateArray())
            {
                var vcodec = Str(f, "vcodec");
                var size = Long(f, "filesize") ?? Long(f, "filesize_approx");
                if (vcodec == "none")
                {
                    if (Str(f, "acodec") is null or "none") continue; // storyboards and the like
                    anyAudio = true;
                    if (size == null) audioKnown = false; else audio = Math.Max(audio ?? 0, size.Value);
                    continue;
                }
                if (Long(f, "height") is long h && h > 0) video.Add(((int)h, size));
            }

            foreach (var g in video.GroupBy(v => v.Height).OrderByDescending(g => g.Key))
            {
                var bytes = g.Max(v => v.Size); // nulls skipped; null only when every size is unknown
                if (anyAudio) bytes = bytes != null && audioKnown && audio != null ? bytes + audio : null;
                list.Add(new QualityOption(g.Key, bytes, bytes is long b ? $"{g.Key}p · {Units.Size(b)}" : $"{g.Key}p"));
            }
        }
        catch (JsonException) { }
        return list;
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static long? Long(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) ? (long)d : null;
}
