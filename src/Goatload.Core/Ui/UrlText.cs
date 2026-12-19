using Goatload.Core.Ipc;

namespace Goatload.Core.Ui;

public static class UrlText
{
    private static readonly char[] Wrapping = ['(', ')', '<', '>', '"', '\'', '[', ']', ',', ';', '.'];

    /// <summary>Every http/https/ftp URL in free text (one per whitespace-separated token), deduped, in order.</summary>
    public static IReadOnlyList<Uri> Extract(string? text)
    {
        var found = new List<Uri>();
        if (string.IsNullOrWhiteSpace(text)) return found;
        foreach (var raw in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var token = raw.Trim(Wrapping);
            var start = token.IndexOf("://", StringComparison.Ordinal);
            if (start < 0) continue;
            // Allow a prefix like "see:" glued to the URL.
            var schemeStart = token.LastIndexOfAny([' ', '(', ':', '='], Math.Max(0, start - 1));
            var candidate = schemeStart >= 0 && schemeStart < start ? token[(schemeStart + 1)..] : token;
            if (Messages.WebUrl(candidate) is { } u && !found.Any(f => f.OriginalString == u.OriginalString))
                found.Add(u);
        }
        return found;
    }
}
