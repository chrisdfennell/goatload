namespace Goatload.Core.Aria2;

public sealed record Aria2Config(int RpcPort, string Secret, int ParentPid, int Connections, int MaxConcurrent, int SpeedLimitKBps, int BtPort, string DhtFile);

public static class Aria2Args
{
    // No --save-session / --input-file (Goatload re-adds jobs from SQLite; aria2's session file would hold
    // cookies in plain text), no log file, and no --continue (it would treat a sparse segmented file as a prefix).
    public static IReadOnlyList<string> Build(Aria2Config c) =>
    [
        "--no-conf=true",
        "--enable-rpc=true",
        "--rpc-listen-all=false",
        $"--rpc-listen-port={c.RpcPort}",
        $"--rpc-secret={c.Secret}",
        $"--stop-with-process={c.ParentPid}",
        $"--split={c.Connections}",
        $"--max-connection-per-server={c.Connections}",
        "--min-split-size=1M",
        $"--max-concurrent-downloads={c.MaxConcurrent}",
        $"--max-overall-download-limit={c.SpeedLimitKBps}K",
        "--auto-file-renaming=false",
        "--allow-overwrite=false",
        "--auto-save-interval=5",
        "--max-tries=10",
        "--retry-wait=5",
        "--connect-timeout=30",
        // aria2 tries a site's IPv6 address first and has no fallback: on a PC without an IPv6 route every such download
        // failed with "a socket operation was attempted to an unreachable network". shortcut: IPv4 only, revisit for IPv6-only networks.
        "--disable-ipv6=true",
        "--timeout=60",
        "--content-disposition-default-utf8=true",
        "--file-allocation=falloc",
        "--disk-cache=32M",
        "--max-download-result=1000",
        "--summary-interval=0",
        "--console-log-level=warn",
        "--show-console-readout=false",
        "--enable-dht=true",
        $"--listen-port={c.BtPort}",
        $"--dht-listen-port={c.BtPort}",
        $"--dht-file-path={c.DhtFile}",
        "--bt-detach-seed-only=true", // seeding torrents never hold one of the max-concurrent-downloads slots
        "--seed-ratio=1.0", // safe default only: each torrent gets its own seed-ratio/seed-time
        "--bt-save-metadata=false",
        "--bt-remove-unselected-file=false",
        "--rpc-max-request-size=24M", // a 16 MB .torrent is ~21.4 MB as base64 in addTorrent
        "--enable-color=false", // its log goes into Goatload's details pane, not a terminal
    ];
}
