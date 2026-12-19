using Goatload.Core;
using Goatload.Core.Aria2;

namespace Goatload.Integration.Tests;

/// <summary>Finds the real aria2c and starts throwaway instances. Missing aria2 is a failure, not a skip.</summary>
public static class Aria2Fixture
{
    public static string Aria2c =>
        ToolPaths.Find("aria2c.exe") ?? throw new InvalidOperationException("aria2c.exe not found: run scripts/get-tools.ps1");

    public static Task<Aria2Process> StartAsync(int parentPid = 0, int connections = 16, int maxConcurrent = 3, int speedLimitKBps = 0)
    {
        var (port, secret) = Aria2Process.NewEndpoint();
        var pid = parentPid == 0 ? Environment.ProcessId : parentPid;
        return Aria2Process.StartAsync(Aria2c, new Aria2Config(port, secret, pid, connections, maxConcurrent, speedLimitKBps,
            Aria2Process.NewEndpoint().port, Path.Combine(Path.GetTempPath(), $"goatload-dht-{Guid.NewGuid():N}.dat")));
    }
}
