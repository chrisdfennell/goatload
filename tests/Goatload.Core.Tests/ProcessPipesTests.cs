using System.Diagnostics;

namespace Goatload.Core.Tests;

[CollectionDefinition(nameof(ThreadPoolLimit), DisableParallelization = true)]
public sealed class ThreadPoolLimit;

// Limits the process-wide thread pool, so it runs alone.
[Collection(nameof(ThreadPoolLimit))]
public sealed class ProcessPipesTests
{
    [Fact]
    public void ReadingChildOutput_LeavesThePoolFree()
    {
        ThreadPool.GetMinThreads(out var minWorkers, out _);
        ThreadPool.GetMaxThreads(out var maxWorkers, out var maxIo);
        var children = new List<Process>();
        try
        {
            // A pool as small as on a 4-core PC that hasn't grown yet, and more readers than it has threads.
            Assert.True(ThreadPool.SetMaxThreads(minWorkers, maxIo));
            for (var i = 0; i < minWorkers; i++)
            {
                var p = Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 30 127.0.0.1")
                    { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
                children.Add(p);
                _ = ProcessPipes.ReadLinesAsync(p.StandardOutput, _ => { });
                _ = ProcessPipes.ReadLinesAsync(p.StandardError, _ => { });
            }
            Thread.Sleep(500);

            // Blocking on purpose: an await would itself need a pool thread to resume.
#pragma warning disable xUnit1031
            Assert.True(Task.Run(() => { }).Wait(TimeSpan.FromSeconds(3)), "pool work waited behind the pipe readers");
#pragma warning restore xUnit1031
        }
        finally
        {
            foreach (var p in children) { try { p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } p.Dispose(); }
            ThreadPool.SetMaxThreads(maxWorkers, maxIo);
        }
    }
}
