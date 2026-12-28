using System.Text;
using Goatload.Core.Ipc;

namespace Goatload.Core.Tests;

public sealed class NativeHostTests
{
    private static async Task<MemoryStream> Frames(params string[] msgs)
    {
        var ms = new MemoryStream();
        foreach (var m in msgs) await Framing.WriteAsync(ms, Encoding.UTF8.GetBytes(m), default);
        ms.Position = 0;
        return ms;
    }

    private static async Task<List<string>> ReadAll(MemoryStream ms)
    {
        ms.Position = 0;
        var list = new List<string>();
        while (await Framing.ReadAsync(ms, default) is { } f) list.Add(Encoding.UTF8.GetString(f));
        return list;
    }

    [Fact]
    public async Task NativeHost_ForwardsAndReplies()
    {
        var stdin = await Frames("{\"type\":\"hello\"}", "{\"type\":\"catch\",\"n\":2}", "{\"type\":\"video\"}");
        var stdout = new MemoryStream();
        await NativeHost.RunAsync(stdin, stdout, m => Task.FromResult<byte[]?>(Encoding.UTF8.GetBytes("re:" + Encoding.UTF8.GetString(m))));
        Assert.Equal(["re:{\"type\":\"hello\"}", "re:{\"type\":\"catch\",\"n\":2}", "re:{\"type\":\"video\"}"], await ReadAll(stdout));
    }

    [Theory]
    [InlineData("{\"type\":\"quit\"}")]
    [InlineData("{\"type\":\"cmd\",\"name\":\"app quit\"}")] // a web page must never drive Goatload
    [InlineData("{\"type\":\"args\",\"args\":[\"--quit\"]}")]
    [InlineData("{\"n\":1}")]
    [InlineData("not json")]
    public async Task NativeHost_OnlyBrowserTypes_AreForwarded(string msg)
    {
        var forwarded = 0;
        var stdout = new MemoryStream();
        await NativeHost.RunAsync(await Frames(msg), stdout, _ => { forwarded++; return Task.FromResult<byte[]?>([]); });
        Assert.Equal(0, forwarded);
        Assert.Equal(["{\"ok\":false,\"error\":\"not-allowed\"}"], await ReadAll(stdout));
    }

    [Fact]
    public async Task NativeHost_SaysWhichCopyOfTheExtensionItIs_WhateverTheMessageClaims()
    {
        var stdout = new MemoryStream();
        await NativeHost.RunAsync(await Frames("{\"type\":\"catch\",\"from\":\"x\"}"), stdout, m => Task.FromResult<byte[]?>(m), "chrome-extension://abc/");
        Assert.Equal(["{\"type\":\"catch\",\"from\":\"chrome-extension://abc/\"}"], await ReadAll(stdout));
    }

    [Fact]
    public async Task NativeHost_AppUnreachable_RepliesError()
    {
        var stdout = new MemoryStream();
        await NativeHost.RunAsync(await Frames("{\"type\":\"hello\"}"), stdout, _ => Task.FromResult<byte[]?>(null));
        Assert.Equal(["{\"ok\":false,\"error\":\"app-unreachable\"}"], await ReadAll(stdout));
    }
}
