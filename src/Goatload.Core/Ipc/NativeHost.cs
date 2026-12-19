namespace Goatload.Core.Ipc;

/// <summary>The browser side of the bridge: frames on stdin are forwarded to the app, replies go to stdout.</summary>
public static class NativeHost
{
    private static readonly byte[] Unreachable = """{"ok":false,"error":"app-unreachable"}"""u8.ToArray();

    public static async Task RunAsync(Stream stdin, Stream stdout, Func<byte[], Task<byte[]?>> forward)
    {
        while (await Framing.ReadAsync(stdin, CancellationToken.None) is { } msg)
            await Framing.WriteAsync(stdout, await forward(msg) ?? Unreachable, CancellationToken.None);
    }
}
