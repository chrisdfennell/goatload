using System.Buffers.Binary;

namespace Goatload.Core.Ipc;

/// <summary>Chrome's native-messaging framing (4-byte little-endian length + UTF-8 JSON), also used on the pipe.</summary>
public static class Framing
{
    public const int MaxBytes = 1_048_576;

    public static async Task WriteAsync(Stream s, ReadOnlyMemory<byte> json, CancellationToken ct)
    {
        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, json.Length);
        await s.WriteAsync(header, ct);
        await s.WriteAsync(json, ct);
        await s.FlushAsync(ct);
    }

    /// <returns>The message, or null on a clean end of stream.</returns>
    public static async Task<byte[]?> ReadAsync(Stream s, CancellationToken ct)
    {
        var header = new byte[4];
        var got = await ReadFullyAsync(s, header, ct);
        if (got == 0) return null;
        if (got < 4) throw new InvalidDataException("truncated length prefix");

        var len = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (len < 0 || len > MaxBytes) throw new InvalidDataException($"message length {(uint)len} is over {MaxBytes}");

        var body = new byte[len];
        if (await ReadFullyAsync(s, body, ct) < len) throw new InvalidDataException("truncated message");
        return body;
    }

    private static async Task<int> ReadFullyAsync(Stream s, byte[] buf, CancellationToken ct)
    {
        var total = 0;
        while (total < buf.Length)
        {
            var n = await s.ReadAsync(buf.AsMemory(total), ct);
            if (n == 0) break;
            total += n;
        }
        return total;
    }
}
