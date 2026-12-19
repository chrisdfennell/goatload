using System.Text;
using Goatload.Core.Ipc;

namespace Goatload.Core.Tests;

public sealed class FramingTests
{
    [Fact]
    public async Task Framing_RoundTrips()
    {
        var ms = new MemoryStream();
        await Framing.WriteAsync(ms, Encoding.UTF8.GetBytes("{\"a\":1}"), default);
        await Framing.WriteAsync(ms, Encoding.UTF8.GetBytes("{\"b\":\"\u00e9\"}"), default);
        Assert.Equal([7, 0, 0, 0], ms.ToArray()[..4]);
        ms.Position = 0;
        Assert.Equal("{\"a\":1}", Encoding.UTF8.GetString((await Framing.ReadAsync(ms, default))!));
        Assert.Equal("{\"b\":\"\u00e9\"}", Encoding.UTF8.GetString((await Framing.ReadAsync(ms, default))!));
        Assert.Null(await Framing.ReadAsync(ms, default));
    }

    [Fact]
    public async Task Framing_RejectsOversize()
    {
        // Only the 4-byte prefix exists: reading the claimed 50 MB would hit EOF, not this exception.
        var ms = new MemoryStream(BitConverter.GetBytes(50 * 1024 * 1024));
        await Assert.ThrowsAsync<InvalidDataException>(() => Framing.ReadAsync(ms, default));
    }

    [Fact]
    public async Task Framing_NegativeLength_Rejected()
    {
        var ms = new MemoryStream(BitConverter.GetBytes(-1));
        await Assert.ThrowsAsync<InvalidDataException>(() => Framing.ReadAsync(ms, default));
    }

    [Fact]
    public async Task Framing_EofReturnsNull() => Assert.Null(await Framing.ReadAsync(new MemoryStream(), default));

    [Fact]
    public async Task Framing_TruncatedBody_Throws()
    {
        var ms = new MemoryStream([10, 0, 0, 0, (byte)'{']);
        await Assert.ThrowsAsync<InvalidDataException>(() => Framing.ReadAsync(ms, default));
    }
}
