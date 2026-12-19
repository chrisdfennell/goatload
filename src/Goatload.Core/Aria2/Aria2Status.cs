namespace Goatload.Core.Aria2;

public sealed record Aria2Status(
    string Gid, string Status, long TotalLength, long CompletedLength, long DownloadSpeed,
    long UploadLength, long UploadSpeed, int Connections, string? Bitfield, int NumPieces,
    string? ErrorCode, string? ErrorMessage, bool Seeder, string? InfoHash, IReadOnlyList<string> FollowedBy, string? TorrentName);

public sealed record Aria2File(int Index, string Path, long Length, long CompletedLength, bool Selected);

public sealed class Aria2Exception(int code, string message) : Exception(message)
{
    public int Code { get; } = code;
}
