using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Goatload.App;

/// <summary>Matches the native title bar to the theme (dark mode flag and caption colour, Windows 11).</summary>
public static partial class WindowLook
{
    private const int DwmUseImmersiveDarkMode = 20;
    private const int DwmCaptionColor = 35;
    private const int DwmTextColor = 36;

    public static void Attach(Window w)
    {
        w.SourceInitialized += (_, _) => Apply(w);
        if (PresentationSource.FromVisual(w) != null) Apply(w);
    }

    public static void Apply(Window w)
    {
        var hwnd = new WindowInteropHelper(w).Handle;
        if (hwnd == IntPtr.Zero) return;
        var dark = Application.Current.TryFindResource("IsDark") is true ? 1 : 0;
        DwmSetWindowAttribute(hwnd, DwmUseImmersiveDarkMode, ref dark, sizeof(int));
        if (Application.Current.TryFindResource("Bg") is SolidColorBrush bg)
        {
            var c = ColorRef(bg.Color);
            DwmSetWindowAttribute(hwnd, DwmCaptionColor, ref c, sizeof(int));
        }
        if (Application.Current.TryFindResource("Text") is SolidColorBrush fg)
        {
            var c = ColorRef(fg.Color);
            DwmSetWindowAttribute(hwnd, DwmTextColor, ref c, sizeof(int));
        }
    }

    private static int ColorRef(Color c) => c.R | (c.G << 8) | (c.B << 16);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
}
