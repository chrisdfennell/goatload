using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Goatload.Core;
using Goatload.Core.Ipc;
using Goatload.Core.Setup;
using Microsoft.Win32;

namespace Goatload.App;

public static class Program
{
    public const string MutexName = @"Local\Goatload.Instance";

    [STAThread]
    public static int Main(string[] args)
    {
        // Chromium starts native hosts with the caller's origin as the first argument and can't pass flags.
        if (args.Length > 0 && (args[0].StartsWith("chrome-extension://", StringComparison.OrdinalIgnoreCase) || args[0] == "--native-host"))
            return RunNativeHost();
        if (args.Length > 0 && args[0] is "--register-native-host" or "--unregister-native-host")
            return RegisterNativeHost(args);
        if (args.Length > 0 && args[0] is "--register-handlers" or "--unregister-handlers")
            return RegisterHandlers(args[0] == "--register-handlers");
        if (args.Length > 0 && args[0] is "--setup" or "--uninstall-cleanup")
            return Setup(args);
        if (args.Length >= 2 && args[0] == "--export-art")
            return ExportArt(args[1]);

        using var mutex = new Mutex(true, MutexName, out var owned);
        if (!owned)
            return PassToRunningInstance(args);
        return RunApp(args);
    }

    /// <summary>Bridges the browser to the running app. No WPF is loaded in this mode.</summary>
    private static int RunNativeHost()
    {
        var pipe = PipeNames.ForCurrentUser();
        var clock = Stopwatch.StartNew();
        var launched = false;

        async Task<byte[]?> Forward(byte[] msg)
        {
            var reply = await PipeClient.SendAsync(pipe, msg, TimeSpan.FromMilliseconds(300));
            if (reply != null) return reply;
            if (!launched)
            {
                launched = true;
                // Shell launch so the app doesn't inherit the browser's stdio pipes.
                try { Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--tray") { UseShellExecute = true }); }
                catch (Exception) { return null; }
            }
            while (clock.ElapsedMilliseconds < 2500)
            {
                reply = await PipeClient.SendAsync(pipe, msg, TimeSpan.FromMilliseconds(250));
                if (reply != null) return reply;
                await Task.Delay(100);
            }
            return null;
        }

        try
        {
            using var stdin = Console.OpenStandardInput();
            using var stdout = Console.OpenStandardOutput();
            NativeHost.RunAsync(stdin, stdout, Forward).GetAwaiter().GetResult();
            return 0;
        }
        catch (Exception)
        {
            return 1;
        }
    }

    /// <summary>--register-native-host &lt;id&gt; [&lt;id&gt;...] / --unregister-native-host, per user (HKCU). Exit code 0 = done.</summary>
    private static int RegisterNativeHost(string[] args)
    {
        var manifestDir = Path.Combine(AppPaths.Data, "native-host");
        try
        {
            if (args[0] == "--unregister-native-host")
                NativeHostRegistration.Unregister(Registry.CurrentUser, manifestDir);
            else
                NativeHostRegistration.Register(Registry.CurrentUser, Environment.ProcessPath!, manifestDir, args.Skip(1));
            return 0;
        }
        catch (Exception)
        {
            return 1;
        }
    }

    /// <summary>--register-handlers / --unregister-handlers: .torrent and magnet: for this user (HKCU).</summary>
    private static int RegisterHandlers(bool register)
    {
        try
        {
            if (register) Handlers.Register(Registry.CurrentUser, Environment.ProcessPath!);
            else Handlers.Unregister(Registry.CurrentUser);
            AssociationsChanged();
            return 0;
        }
        catch (Exception)
        {
            return 1;
        }
    }

    /// <summary>--setup [--autostart] [--handlers] / --uninstall-cleanup: what the installer calls. Exit code 0 = done.</summary>
    private static int Setup(string[] args)
    {
        try
        {
            if (args[0] == "--setup")
            {
                var handlers = args.Contains("--handlers");
                var ids = Path.Combine(AppContext.BaseDirectory, "ids.json");
                SetupCommand.Install(Registry.CurrentUser, Environment.ProcessPath!, AppPaths.Data, ids, args.Contains("--autostart"), handlers);
                if (handlers) AssociationsChanged();
            }
            else
            {
                SetupCommand.Uninstall(Registry.CurrentUser, AppPaths.Data);
                AssociationsChanged();
            }
            return 0;
        }
        catch (Exception)
        {
            return 1;
        }
    }

    /// <summary>SHCNE_ASSOCCHANGED: Explorer re-reads file and protocol associations.</summary>
    internal static void AssociationsChanged() => SHChangeNotify(0x08000000, 0, 0, 0);

    [System.Runtime.InteropServices.DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, uint flags, nint item1, nint item2);

    private static int PassToRunningInstance(string[] args)
    {
        args = ArgRouter.Absolutize(args); // this process's working directory means nothing to the first instance
        var msg = args.Contains("--quit")
            ? JsonSerializer.SerializeToUtf8Bytes(new { type = "quit" })
            : JsonSerializer.SerializeToUtf8Bytes(new { type = "args", args });
        // The first instance may still be starting: give its pipe a few seconds.
        for (var i = 0; i < 10; i++)
        {
            if (PipeClient.SendAsync(PipeNames.ForCurrentUser(), msg, TimeSpan.FromMilliseconds(500)).GetAwaiter().GetResult() != null)
                return 0;
        }
        return 1;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ExportArt(string dir)
    {
        GoatArt.Export(dir);
        return 0;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int RunApp(string[] args)
    {
        if (args.Contains("--quit")) return 0; // nothing running to quit
        var app = new App(args);
        app.InitializeComponent();
        return app.Run();
    }
}
