using System.Text.Json;

namespace Goatload.Core.Ipc;

/// <summary>The browser side of the bridge: frames on stdin are forwarded to the app, replies go to stdout.</summary>
public static class NativeHost
{
    private static readonly byte[] Unreachable = """{"ok":false,"error":"app-unreachable"}"""u8.ToArray();
    /// <summary>What the extension sends; "args" and "quit" are for a second Goatload.exe only, never the browser's.</summary>
    private static readonly string[] BrowserTypes = ["catch", "video", "hello"];

    public static async Task RunAsync(Stream stdin, Stream stdout, Func<byte[], Task<byte[]?>> forward)
    {
        while (await Framing.ReadAsync(stdin, CancellationToken.None) is { } msg)
            await Framing.WriteAsync(stdout, FromBrowser(msg) ? await forward(msg) ?? Unreachable : Messages.Error("not-allowed"), CancellationToken.None);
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
