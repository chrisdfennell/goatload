using System.Runtime.CompilerServices;

namespace Goatload.Integration.Tests;

internal static class ThreadPoolSetup
{
    // Each aria2c, yt-dlp and ffmpeg these tests run holds two pool threads in blocking pipe reads (Windows redirects
    // stdout/stderr through synchronous pipes). With several test classes at once on a 4-core runner that is more than
    // the default minimum (one thread per core), and the pool adds threads slowly, so Kestrel and HttpClient work
    // queued behind them waited 20 s. Start with enough threads instead.
#pragma warning disable CA2255 // a test assembly, not a library
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Init()
    {
        ThreadPool.GetMinThreads(out _, out var io);
        ThreadPool.SetMinThreads(Math.Max(64, Environment.ProcessorCount), io);
    }
}
