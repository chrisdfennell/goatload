global using GoatApp = Goatload.App.App;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Goatload.App;
using Goatload.Core.Downloads;

namespace Goatload.StoreArt;

/// <summary>
/// Dev-only: writes the browser-store images to artifacts/store-assets (or the folder given). The screenshots are the
/// real Goatload windows and theme dictionaries, filled with made-up downloads and rendered offscreen: no window is
/// shown, no aria2 starts, nothing in %LOCALAPPDATA%\Goatload is read or written, and the running app is untouched.
/// </summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Never let the dispatcher run a queued item: Application's constructor queues App.OnStartup, which would load
        // Chris's settings, start aria2 and open GoatDialogs. Layout and rendering below are synchronous; anything that
        // tries to pump throws instead, and every error goes to the console, never to a window.
        using var noPump = Dispatcher.CurrentDispatcher.DisableProcessing();
        try { return Run(args); }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }

    private static int Run(string[] args)
    {
        var outDir = Path.GetFullPath(args.Length > 0 ? args[0] : Path.Combine(RepoRoot(), "artifacts", "store-assets"));
        var chrome = Directory.CreateDirectory(Path.Combine(outDir, "chrome")).FullName;
        var edge = Directory.CreateDirectory(Path.Combine(outDir, "edge")).FullName;
        var firefox = Directory.CreateDirectory(Path.Combine(outDir, "firefox")).FullName;

        var app = new GoatApp([]); // never Run, never pumped: no OnStartup, so no settings, vault, store, aria2 or pipe
        app.InitializeComponent();
        // Seam: MainWindow's details pane asks App.Manager for log notes. A manager with no store or engine
        // answers those from memory (none) and is never asked to do anything else here.
        typeof(GoatApp).GetProperty(nameof(GoatApp.Manager), BindingFlags.Public | BindingFlags.Instance)!
            .SetValue(app, new DownloadManager(null!, null!, () => FakeYard.Settings, TimeProvider.System));

        var shots = new (string File, Func<BitmapSource> Make)[]
        {
            ("screenshot-1-main-dusk.png", () => { Theme(app, "Dusk"); return Shots.MainWindowShot(app); }),
            ("screenshot-2-catch-box.png", () => { Theme(app, "Dusk"); return Shots.Catch(app); }),
            ("screenshot-3-main-hayloft.png", () => { Theme(app, "Hayloft"); return Shots.MainWindowShot(app); }),
        };
        foreach (var (file, make) in shots)
        {
            var png = Encode(make(), opaque: true);
            File.WriteAllBytes(Path.Combine(chrome, file), png);
            File.WriteAllBytes(Path.Combine(edge, file), png); // Edge takes the same 1280x800
        }
        Theme(app, "Dusk");

        File.WriteAllBytes(Path.Combine(chrome, "promo-small-440x280.png"), Encode(Promo.Tile(), opaque: true));
        File.WriteAllBytes(Path.Combine(chrome, "promo-marquee-1400x560.png"), Encode(Promo.Marquee(), opaque: true));
        File.WriteAllBytes(Path.Combine(chrome, "store-icon-128.png"), Encode(Promo.ChromeIcon(), opaque: false));
        File.WriteAllBytes(Path.Combine(firefox, "icon-128.png"), Encode(GoatArt.Render(128), opaque: false));

        // Edge's logo is the one --export-art writes; run that code path into a scratch folder and keep the logo.
        var scratch = Directory.CreateTempSubdirectory("goatload-art-").FullName;
        try
        {
            GoatArt.Export(scratch);
            File.Copy(Path.Combine(scratch, "store-logo-300.png"), Path.Combine(edge, "store-logo-300.png"), overwrite: true);
        }
        finally { Directory.Delete(scratch, true); }

        foreach (var f in Directory.GetFiles(outDir, "*.png", SearchOption.AllDirectories).Order())
        {
            var frame = BitmapFrame.Create(new Uri(f), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            Console.WriteLine($"{Path.GetRelativePath(outDir, f),-40} {frame.PixelWidth}x{frame.PixelHeight} {frame.Format}");
        }
        return 0;
    }

    /// <summary>App.ApplyTheme's swap, with the URI made absolute: a relative one would resolve against this exe.</summary>
    private static void Theme(GoatApp app, string name) =>
        app.Resources.MergedDictionaries[0] = new ResourceDictionary { Source = new Uri($"pack://application:,,,/Goatload;component/Themes/{name}.xaml") };

    private static string RepoRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "Goatload.slnx"))) return d.FullName;
        throw new InvalidOperationException("Run from inside the Goatload repo, or pass an output folder.");
    }

    /// <summary>The stores want screenshots and promo tiles as 24-bit PNG with no alpha; icons keep theirs.</summary>
    public static byte[] Encode(BitmapSource src, bool opaque)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(opaque ? new FormatConvertedBitmap(src, PixelFormats.Bgr24, null, 0) : src));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    public static BitmapSource Render(Visual v, int w, int h)
    {
        var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(v);
        bmp.Freeze();
        return bmp;
    }

    /// <summary>Lets item generation and layout settle (synchronously; see Main) before rendering.</summary>
    public static void Settle(UIElement e, Size size)
    {
        for (var i = 0; i < 3; i++)
        {
            e.Measure(size);
            e.Arrange(new Rect(size));
            e.UpdateLayout();
        }
    }
}
