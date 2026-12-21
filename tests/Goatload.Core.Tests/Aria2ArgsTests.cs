using Goatload.Core.Aria2;

namespace Goatload.Core.Tests;

public sealed class Aria2ArgsTests
{
    private static readonly IReadOnlyList<string> Args = Aria2Args.Build(new Aria2Config(6800, "s", 123, 16, 3, 0, 51881, @"C:\d\dht.dat"));

    [Theory]
    [InlineData("--enable-rpc=true")]
    [InlineData("--rpc-listen-all=false")]
    [InlineData("--rpc-listen-port=6800")]
    [InlineData("--rpc-secret=s")]
    [InlineData("--stop-with-process=123")]
    [InlineData("--split=16")]
    [InlineData("--max-connection-per-server=16")]
    [InlineData("--min-split-size=1M")]
    [InlineData("--max-concurrent-downloads=3")]
    [InlineData("--max-overall-download-limit=0K")]
    [InlineData("--auto-file-renaming=false")]
    [InlineData("--allow-overwrite=false")]
    [InlineData("--auto-save-interval=5")]
    [InlineData("--max-tries=10")]
    [InlineData("--retry-wait=5")]
    [InlineData("--connect-timeout=30")]
    [InlineData("--timeout=60")]
    [InlineData("--content-disposition-default-utf8=true")]
    [InlineData("--file-allocation=falloc")]
    [InlineData("--disk-cache=32M")]
    [InlineData("--max-download-result=1000")]
    [InlineData("--summary-interval=0")]
    [InlineData("--console-log-level=warn")]
    [InlineData("--no-conf=true")]
    [InlineData("--show-console-readout=false")]
    [InlineData("--enable-color=false")]
    [InlineData("--disable-ipv6=true")]
    public void Build_ContainsPinnedArgs(string arg) => Assert.Contains(arg, Args);

    [Fact]
    public void Build_NeverPersistsSessionsOrLogs() =>
        Assert.DoesNotContain(Args, a => a.StartsWith("--save-session") || a.StartsWith("--input-file") || a.StartsWith("--log=") || a.StartsWith("--continue"));

    [Fact]
    public void Build_SpeedLimitInKilobytes() =>
        Assert.Contains("--max-overall-download-limit=500K", Aria2Args.Build(new Aria2Config(1, "s", 1, 4, 2, 500, 51881, "d")));

    [Theory]
    [InlineData("--enable-dht=true")]
    [InlineData("--listen-port=51881")]
    [InlineData("--dht-listen-port=51881")]
    [InlineData(@"--dht-file-path=C:\d\dht.dat")]
    [InlineData("--seed-ratio=1.0")]
    [InlineData("--bt-detach-seed-only=true")]
    [InlineData("--bt-save-metadata=false")]
    [InlineData("--bt-remove-unselected-file=false")]
    [InlineData("--rpc-max-request-size=24M")]
    public void Build_HasBtArgs(string arg) => Assert.Contains(arg, Args);
}
