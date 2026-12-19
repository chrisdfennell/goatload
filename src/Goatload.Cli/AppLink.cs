using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Goatload.Core;
using Goatload.Core.Ipc;

namespace Goatload.Cli;

/// <summary>The pipe to the running Goatload; starts it in the tray first when it isn't running, as the browser bridge does.</summary>
internal static class AppLink
{
    /// <summary>Overrides where Goatload.exe is (the tests point it at their build).</summary>
    public const string AppVariable = "GOATLOAD_APP";
    private static readonly byte[] Hello = """{"type":"hello"}"""u8.ToArray();

    /// <returns>The app's reply, or null when it can't be reached or started.</returns>
    public static async Task<JsonNode?> SendAsync(JsonObject msg, TimeSpan replyTimeout)
    {
        var pipe = PipeNames.ForCurrentUser();
        if (!await ReachableAsync(pipe) && !await StartAsync(pipe)) return null;
        // Sent once: a broken reply must not add a download twice.
        var reply = await PipeClient.SendAsync(pipe, JsonSerializer.SerializeToUtf8Bytes(msg), TimeSpan.FromSeconds(2), replyTimeout);
        return reply == null ? null : JsonNode.Parse(reply);
    }

    private static async Task<bool> ReachableAsync(string pipe) =>
        await PipeClient.SendAsync(pipe, Hello, TimeSpan.FromMilliseconds(300)) != null;

    private static async Task<bool> StartAsync(string pipe)
    {
        var exe = AppExe();
        if (exe == null) return false;
        // Shell launch: the app must not inherit this console's (or an MCP client's) stdin and stdout.
        try { Process.Start(new ProcessStartInfo(exe, "--tray") { UseShellExecute = true }); }
        catch (Exception) { return false; }
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < TimeSpan.FromSeconds(20))
        {
            if (await ReachableAsync(pipe)) return true;
            await Task.Delay(200);
        }
        return false;
    }

    /// <summary>Installed: Goatload.exe is one folder up from cli\goatload.exe.</summary>
    public static string? AppExe() =>
        new[]
        {
            Environment.GetEnvironmentVariable(AppVariable),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Goatload.exe")),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Goatload", "Goatload.exe"),
        }.FirstOrDefault(p => !string.IsNullOrEmpty(p) && File.Exists(p));
}

/// <summary>The command line's private unlock: the app's token, kept (DPAPI, this user) until it locks. The MCP server never reads it.</summary>
internal static class Session
{
    private const string Purpose = "Goatload.cli";
    private static string FilePath => Path.Combine(AppPaths.Data, "cli-session");

    public static string? Load()
    {
        try { return File.Exists(FilePath) ? System.Text.Encoding.UTF8.GetString(Core.Store.Secrets.Unprotect(File.ReadAllBytes(FilePath), Purpose)) : null; }
        catch (Exception) { return null; }
    }

    public static void Save(string token) =>
        File.WriteAllBytes(FilePath, Core.Store.Secrets.Protect(System.Text.Encoding.UTF8.GetBytes(token), Purpose));

    public static void Delete()
    {
        try { File.Delete(FilePath); } catch (IOException) { }
    }
}
