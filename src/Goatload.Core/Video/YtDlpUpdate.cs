using System.ComponentModel;
using System.Diagnostics;

namespace Goatload.Core.Video;

/// <summary>Runs <c>yt-dlp -U</c> at most once a day, and only on the copy Goatload ships.</summary>
public static class YtDlpUpdate
{
    // A last-update time in the future (clock moved back) would otherwise block updates until then.
    public static bool IsDue(DateTimeOffset? last, DateTimeOffset now) =>
        last is not { } l || now - l >= TimeSpan.FromHours(24) || l > now;

    /// <summary>Only the copy under the app's own tools folder is ours; a PATH copy belongs to winget and is never self-updated.</summary>
    public static bool IsOurs(string ytDlpPath, string appBaseDir)
    {
        var tools = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(appBaseDir, "tools"))) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(ytDlpPath).StartsWith(tools, StringComparison.OrdinalIgnoreCase);
    }

    public static async Task<bool> RunAsync(string ytDlpPath)
    {
        if (!File.Exists(ytDlpPath)) return false;
        var psi = new ProcessStartInfo(ytDlpPath) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in new[] { "--ignore-config", "--no-colors", "-U" }) psi.ArgumentList.Add(a);
        try
        {
            using var p = Process.Start(psi)!;
            // Drain both pipes so a chatty update can't block on a full buffer.
            var drain = Task.WhenAll(ProcessPipes.ReadLinesAsync(p.StandardOutput, _ => { }), ProcessPipes.ReadLinesAsync(p.StandardError, _ => { }));
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
            try { await p.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException)
            {
                try { p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                return false;
            }
            await drain;
            return p.ExitCode == 0;
        }
        catch (Win32Exception) { return false; }
    }
}
