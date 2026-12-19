using System.IO.Pipes;

namespace Goatload.Core.Ipc;

/// <summary>Per-user named pipe; each framed request gets one framed reply. A bad frame drops only its connection.</summary>
public sealed class PipeServer(string name, Func<byte[], Task<byte[]>> handle) : IAsyncDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private Task? _loop;

    public void Start() => _loop = Task.Run(() => AcceptLoopAsync(_cts.Token));

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            NamedPipeServerStream pipe;
            try
            {
                pipe = new NamedPipeServerStream(name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(ct);
            }
            catch (OperationCanceledException) { return; }
            catch (IOException) { await Task.Delay(100, CancellationToken.None); continue; }
            _ = ServeAsync(pipe, ct);
        }
    }

    private async Task ServeAsync(NamedPipeServerStream pipe, CancellationToken ct)
    {
        await using (pipe)
        {
            try
            {
                // Stopping cancels the wait for the next request, never a reply already being written
                // (a "quit" request stops the server and must still get its answer).
                while (await Framing.ReadAsync(pipe, ct) is { } msg)
                    await Framing.WriteAsync(pipe, await AnswerAsync(msg), CancellationToken.None);
            }
            catch (Exception e) when (e is InvalidDataException or IOException or OperationCanceledException or ObjectDisposedException) { }
        }
    }

    /// <summary>A handler that throws still answers: a dropped pipe makes the native host send the request again.</summary>
    private async Task<byte[]> AnswerAsync(byte[] msg)
    {
        try { return await handle(msg); }
        catch (Exception) { return Messages.Error("failed"); }
    }

    public async ValueTask DisposeAsync()
    {
        await _cts.CancelAsync();
        if (_loop != null) await _loop;
        _cts.Dispose();
    }
}
