using System.Text.Json;

namespace Goatload.Core.Ipc;

/// <summary>
/// Two copies of the extension in one browser (Edge takes the one from the Chrome store too) both catch every download.
/// The second copy gets the first one's answer and nothing is added: accepted, both cancel in the browser; not
/// accepted, both let the browser carry on. The same copy sending a link again is somebody who wants it again.
/// </summary>
public sealed class TwinCatch(TimeProvider time)
{
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(5);
    private readonly Lock _lock = new();
    private readonly List<(string What, string From, long At, Task<byte[]> Answer)> _seen = [];

    public Task<byte[]> AnswerAsync(JsonElement message, Func<Task<byte[]>> handle)
    {
        if (Text(message, "from") is not { Length: > 0 } from || Text(message, "url") is not { Length: > 0 } url) return handle();
        var what = $"{Messages.TypeOf(message)} {message.TryGetProperty("private", out var p) && p.ValueKind == JsonValueKind.True} {url}";
        TaskCompletionSource<byte[]> answer;
        lock (_lock)
        {
            _seen.RemoveAll(s => time.GetElapsedTime(s.At) > Window);
            var first = _seen.FindIndex(s => s.What == what && s.From != from);
            if (first >= 0) { var twin = _seen[first].Answer; _seen.RemoveAt(first); return twin; }
            answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _seen.Add((what, from, time.GetTimestamp(), answer.Task));
        }
        return RunAsync(handle, answer);
    }

    private static async Task<byte[]> RunAsync(Func<Task<byte[]>> handle, TaskCompletionSource<byte[]> answer)
    {
        try { var reply = await handle(); answer.SetResult(reply); return reply; }
        catch (Exception) { answer.SetResult(Messages.Error("failed")); throw; }
    }

    private static string? Text(JsonElement e, string key) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
