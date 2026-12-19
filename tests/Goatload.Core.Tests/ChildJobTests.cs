using System.Diagnostics;
using Goatload.Core.Video;

namespace Goatload.Core.Tests;

public sealed class ChildJobTests
{
    [Fact]
    public void Add_PutsProcessInTheKillOnCloseJob()
    {
        var psi = new ProcessStartInfo("cmd.exe", "/c ping -n 30 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        using var p = Process.Start(psi)!;
        try
        {
            Assert.False(ChildJob.Contains(p));
            ChildJob.Add(p);
            Assert.True(ChildJob.Contains(p));
        }
        finally { p.Kill(entireProcessTree: true); }
    }
}
