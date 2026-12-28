using System.Text.Json;
using System.Text.Json.Nodes;

namespace Goatload.Core.Ipc;

/// <summary>The browser side of the bridge: frames on stdin are forwarded to the app, replies go to stdout.</summary>
public static class NativeHost
{
    private static readonly byte[] Unreachable = """{"ok":false,"error":"app-unreachable"}"""u8.ToArray();
    /// <summary>What the extension sends; "args" and "quit" are for a second Goatload.exe only, never the browser's.</summary>
    private static readonly string[] BrowserTypes = ["catch", "video", "hello"];

    /// <param name="from">Which copy of the extension this is, as the browser says it: the app tells two of them apart (TwinCatch).</param>
    public static async Task RunAsync(Stream stdin, Stream stdout, Func<byte[], Task<byte[]?>> forward, string? from = null)
    {
        while (await Framing.ReadAsync(stdin, CancellationToken.None) is { } msg)
            await Framing.WriteAsync(stdout, FromBrowser(msg) ? await forward(Signed(msg, from)) ?? Unreachable : Messages.Error("not-allowed"), CancellationToken.None);
    }

    private static byte[] Signed(byte[] msg, string? from)
    {
        if (string.IsNullOrEmpty(from) || JsonNode.Parse(msg) is not JsonObject o) return msg;
        o["from"] = from;
        return JsonSerializer.SerializeToUtf8Bytes(o);
    }

    private static bool FromBrowser(byte[] msg)
    {
        try
        {
            using var doc = JsonDocument.Parse(msg);
            return BrowserTypes.Contains(Messages.TypeOf(doc.RootElement));
        }
        catch (JsonException) { return false; }
    }
}
