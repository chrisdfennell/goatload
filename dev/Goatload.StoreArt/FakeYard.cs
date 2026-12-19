using Goatload.Core;
using Goatload.Core.Downloads;
using Goatload.Core.Files;
using Goatload.Core.Store;

namespace Goatload.StoreArt;

/// <summary>Made-up downloads of ordinary public files, as the poll would hand them to the main window.</summary>
public static class FakeYard
{
    public const string Mirror = "https://mirror.example.net";
    public static Settings Settings { get; } = new() { DownloadRoot = @"D:\Downloads\Goatload" };

    public static long TotalSpeed => Snapshots().Sum(s => s.SpeedBps);

    public static IReadOnlyList<DownloadSnapshot> Snapshots() =>
    [
        Row(14, "ubuntu-26.04-desktop-amd64.iso", DownloadStatus.Downloading, 6_668_896_256, 0.46, 17_830_000, 16, pieces: 6360),
        Row(13, "blender-5.2-windows-x64.zip", DownloadStatus.Downloading, 438_304_768, 0.71, 6_240_000, 8, pieces: 418),
        Row(12, "The General (1926).mp4", DownloadStatus.Paused, 1_503_238_553, 0.38, kind: DownloadKind.Video),
        Row(11, "inkscape-1.5_x64.msi", DownloadStatus.Paused, 136_314_880, 0.52, conns: 6, pieces: 130),
        Row(10, "debian-13.3.0-amd64-netinst.iso", DownloadStatus.Seeding, 790_626_304, 1, kind: DownloadKind.Torrent, uploaded: 1_012_400_000),
        Row(9, "kicad-10.0.1-x86_64.exe", DownloadStatus.Queued, 1_288_490_188, 0),
        Row(8, "barnyard-radio-ep212.mp3", DownloadStatus.Finished, 61_341_696, 1),
        Row(7, "LibreOffice_25.8.4_Win_x86-64.msi", DownloadStatus.Finished, 349_175_808, 1),
        Row(6, "gimp-3.2.2-setup.exe", DownloadStatus.Finished, 412_090_368, 1),
        Row(5, "python-3.15.1-amd64.exe", DownloadStatus.Finished, 29_884_416, 1),
        Row(4, "Nosferatu (1922).mp4", DownloadStatus.Finished, 1_127_481_344, 1, kind: DownloadKind.Video),
        Row(3, "7z2601-x64.exe", DownloadStatus.Finished, 1_650_688, 1),
        Row(2, "vlc-3.0.23-win64.exe", DownloadStatus.Finished, 44_040_192, 1),
        Row(1, "openjdk-25.0.2_windows-x64_bin.zip", DownloadStatus.Finished, 196_083_712, 1),
    ];

    private static DownloadSnapshot Row(long id, string name, DownloadStatus status, long total, double progress,
        long speed = 0, int conns = 0, int pieces = 0, DownloadKind kind = DownloadKind.File, long uploaded = 0)
    {
        string? bitfield = null;
        if (pieces > 0 && progress < 1)
            (bitfield, progress) = Bitfield(pieces, conns, progress, (int)id);
        var category = kind == DownloadKind.Video ? Category.Video : kind == DownloadKind.Torrent ? Category.Torrents : Categorizer.For(name);
        var record = new DownloadRecord
        {
            Id = id,
            Kind = kind,
            Url = $"{Mirror}/pub/{Uri.EscapeDataString(name)}",
            FileName = name,
            Dir = Settings.FolderFor(category),
            Category = category,
            Status = status,
            TotalBytes = total,
            DoneBytes = (long)(total * progress),
            UploadedBytes = uploaded,
            CreatedAt = DateTimeOffset.Now.AddMinutes(-id * 7),
        };
        return new DownloadSnapshot(record, speed, status == DownloadStatus.Downloading ? conns : 0, bitfield, bitfield == null ? 0 : pieces);
    }

    /// <summary>
    /// aria2-style bitfield (hex, MSB = piece 0) for a segmented pull: each connection fills its own stretch from the
    /// front, some further along than others. Returns the bitfield and the progress it really adds up to.
    /// </summary>
    public static (string Hex, double Progress) Bitfield(int pieces, int conns, double progress, int seed)
    {
        var rnd = new Random(seed);
        var done = new bool[pieces];
        for (var c = 0; c < conns; c++)
        {
            int start = c * pieces / conns, end = (c + 1) * pieces / conns;
            var frac = Math.Clamp(progress + (rnd.NextDouble() - 0.5) * 0.6, 0.08, 1);
            for (var p = start; p < start + (int)((end - start) * frac); p++) done[p] = true;
        }
        var hex = new char[(pieces + 3) / 4];
        for (var i = 0; i < hex.Length; i++)
        {
            var nibble = 0;
            for (var b = 0; b < 4; b++)
                if (i * 4 + b < pieces && done[i * 4 + b]) nibble |= 8 >> b;
            hex[i] = "0123456789abcdef"[nibble];
        }
        return (new string(hex), (double)done.Count(d => d) / pieces);
    }
}
