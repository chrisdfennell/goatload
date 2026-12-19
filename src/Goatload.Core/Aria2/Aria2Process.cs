using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace Goatload.Core.Aria2;

/// <summary>The aria2c child process: RPC on loopback, random port and secret, output kept in memory only.</summary>
public sealed class Aria2Process : IAsyncDisposable
{
    private const int OutputLines = 200;
    private readonly Process _p;
    private readonly HttpClient _http;
    private readonly Queue<string> _output = new();

    public IAria2 Client { get; }
    public int Port { get; }
    public int ProcessId => _p.Id;

    public IReadOnlyList<string> RecentOutput
    {
        get { lock (_output) return [.. _output]; }
    }

    private Aria2Process(Process p, int port, string secret)
    {
        _p = p;
        Port = port;
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        Client = new Aria2Client(_http, port, secret);
    }

    public static (int port, string secret) NewEndpoint()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return (port, Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32)));
    }

    public static async Task<Aria2Process> StartAsync(string aria2cPath, Aria2Config cfg)
    {
        var psi = new ProcessStartInfo(aria2cPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
        };
        foreach (var a in Aria2Args.Build(cfg)) psi.ArgumentList.Add(a);

        var p = Process.Start(psi) ?? throw new InvalidOperationException("aria2c did not start");
        var self = new Aria2Process(p, cfg.RpcPort, cfg.Secret);
        p.OutputDataReceived += (_, e) => self.Keep(e.Data);
        p.ErrorDataReceived += (_, e) => self.Keep(e.Data);
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();

        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (true)
        {
            try
            {
                await self.Client.GetVersionAsync();
                return self;
            }
            catch (Exception) when (DateTime.UtcNow < deadline && !p.HasExited)
            {
                await Task.Delay(50);
            }
            catch (Exception e)
            {
                self.Kill();
                throw new InvalidOperationException(
                    "aria2c did not answer within 5 s: " + string.Join(" | ", self.RecentOutput.TakeLast(5)), e);
            }
        }
    }

    private void Keep(string? line)
    {
        if (line == null) return;
        lock (_output)
        {
            _output.Enqueue(line);
            while (_output.Count > OutputLines) _output.Dequeue();
        }
    }

    /// <summary>Hard kill (tests simulate a crash with it).</summary>
    public void Kill()
    {
        try { if (!_p.HasExited) _p.Kill(entireProcessTree: true); _p.WaitForExit(5000); }
        catch (InvalidOperationException) { }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (!_p.HasExited)
            {
                // Graceful shutdown makes aria2 write its .aria2 control files.
                try { await Client.ShutdownAsync(); } catch (Exception) { }
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                try { await _p.WaitForExitAsync(cts.Token); } catch (OperationCanceledException) { }
            }
        }
        finally
        {
            Kill();
            _p.Dispose();
            _http.Dispose();
        }
    }
}
