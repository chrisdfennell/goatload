namespace Goatload.Core;

/// <summary>Reads a child process's redirected output without tying up the thread pool.</summary>
public static class ProcessPipes
{
    // Process opens its pipes for synchronous I/O on Windows, so ReadLineAsync, ReadToEndAsync and BeginOutputReadLine
    // all park a pool thread in a blocking read for as long as the child runs. A few children then starve the pool
    // (UI continuations, the aria2 RPC, the browser pipe), so each pipe gets its own thread instead.
    public static Task ReadLinesAsync(StreamReader reader, Action<string> onLine) =>
        Task.Factory.StartNew(() => { while (reader.ReadLine() is { } line) onLine(line); },
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
}
