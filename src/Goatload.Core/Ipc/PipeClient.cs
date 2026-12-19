using System.IO.Pipes;

namespace Goatload.Core.Ipc;

public static class PipeClient
{
    /// <returns>The reply, or null when nothing is listening or the connection breaks.</returns>
    public static async Task<byte[]?> SendAsync(string name, byte[] json, TimeSpan connectTimeout, TimeSpan? replyTimeout = null)
    {
        try
        {
            await using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await pipe.ConnectAsync((int)connectTimeout.TotalMilliseconds);
            using var cts = new CancellationTokenSource(replyTimeout ?? TimeSpan.FromSeconds(30));
            await Framing.WriteAsync(pipe, json, cts.Token);
            return await Framing.ReadAsync(pipe, cts.Token);
        }
        catch (Exception e) when (e is TimeoutException or IOException or OperationCanceledException or InvalidDataException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
