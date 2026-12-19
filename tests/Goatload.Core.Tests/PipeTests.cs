using System.IO.Pipes;
using System.Text;
using Goatload.Core.Ipc;

namespace Goatload.Core.Tests;

public sealed class PipeTests
{
    private static string Name() => "Goatload-test-" + Guid.NewGuid().ToString("N");

    [Fact]
    public void PipeName_IsPerUser() =>
        Assert.Equal("Goatload-" + System.Security.Principal.WindowsIdentity.GetCurrent().User!.Value, PipeNames.ForCurrentUser());

    [Fact]
    public async Task Pipe_RequestResponse()
    {
        var name = Name();
        await using var server = new PipeServer(name, m => Task.FromResult(Encoding.UTF8.GetBytes("echo:" + Encoding.UTF8.GetString(m))));
        server.Start();
        var replies = await Task.WhenAll(Enumerable.Range(0, 5).Select(i =>
            PipeClient.SendAsync(name, Encoding.UTF8.GetBytes($"m{i}"), TimeSpan.FromSeconds(2))));
        Assert.Equal(Enumerable.Range(0, 5).Select(i => $"echo:m{i}"), replies.Select(r => Encoding.UTF8.GetString(r!)));
    }

    [Fact]
    public async Task Pipe_HandlerThrows_RepliesError()
    {
        var name = Name();
        await using var server = new PipeServer(name, _ => throw new Goatload.Core.Aria2.Aria2Exception(1, "refused"));
        server.Start();
        var reply = await PipeClient.SendAsync(name, "{}"u8.ToArray(), TimeSpan.FromSeconds(2));
        Assert.Equal("{\"ok\":false,\"error\":\"failed\"}", Encoding.UTF8.GetString(reply!));
    }

    [Fact]
    public async Task Pipe_NothingListening_ReturnsNull() =>
        Assert.Null(await PipeClient.SendAsync(Name(), "{}"u8.ToArray(), TimeSpan.FromMilliseconds(200)));

    [Fact]
    public async Task Pipe_BadFrame_ClosesOnlyThatConnection()
    {
        var name = Name();
        await using var server = new PipeServer(name, m => Task.FromResult(m));
        server.Start();

        using (var bad = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous))
        {
            await bad.ConnectAsync(2000);
            await bad.WriteAsync(BitConverter.GetBytes(50 * 1024 * 1024));
            await bad.FlushAsync();
            var buf = new byte[4];
            Assert.Equal(0, await bad.ReadAsync(buf)); // server hung up
        }

        var ok = await PipeClient.SendAsync(name, "{\"x\":1}"u8.ToArray(), TimeSpan.FromSeconds(2));
        Assert.Equal("{\"x\":1}", Encoding.UTF8.GetString(ok!));
    }
}

public sealed class PipeStopTests
{
    [Fact]
    public async Task Pipe_StopDuringRequest_StillReplies()
    {
        var name = "Goatload-test-" + Guid.NewGuid().ToString("N");
        PipeServer? server = null;
        server = new PipeServer(name, async m =>
        {
            var stop = server!.DisposeAsync(); // the request itself stops the server, like "quit"
            await Task.Delay(50);
            return m;
        });
        server.Start();
        var reply = await PipeClient.SendAsync(name, "{\"type\":\"quit\"}"u8.ToArray(), TimeSpan.FromSeconds(2));
        Assert.NotNull(reply);
    }
}
