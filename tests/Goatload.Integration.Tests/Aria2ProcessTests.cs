using System.Diagnostics;
using System.Net.NetworkInformation;

namespace Goatload.Integration.Tests;

public sealed class Aria2ProcessTests
{

    [Fact]
    public async Task StartAsync_AnswersGetVersion_OnLoopbackOnly()
    {
        var aria = await Aria2Fixture.StartAsync();
        var pid = aria.ProcessId;
        Assert.Equal("1.37.0", await aria.Client.GetVersionAsync());

        var listeners = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Where(e => e.Port == aria.Port).ToList();
        Assert.NotEmpty(listeners);
        Assert.All(listeners, e => Assert.True(System.Net.IPAddress.IsLoopback(e.Address), e.ToString()));

        await aria.DisposeAsync();
        Assert.True(HasExited(pid));
    }

    [Fact]
    public async Task ParentExit_StopsAria2()
    {
        // A short-lived stand-in parent (about 3 s).
        using var parent = Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 4 127.0.0.1 >nul") { CreateNoWindow = true, UseShellExecute = false })!;
        var aria = await Aria2Fixture.StartAsync(parentPid: parent.Id);
        try
        {
            await parent.WaitForExitAsync();
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (!HasExited(aria.ProcessId) && DateTime.UtcNow < deadline) await Task.Delay(200);
            Assert.True(HasExited(aria.ProcessId), "aria2 still running 10 s after its parent exited");
        }
        finally { aria.Kill(); }
    }

    private static bool HasExited(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return p.HasExited; }
        catch (ArgumentException) { return true; }
    }
}
