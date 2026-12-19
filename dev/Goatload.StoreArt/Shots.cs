using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using Goatload.App;
using Goatload.Core.Ipc;

namespace Goatload.StoreArt;

/// <summary>1280x800 screenshots of the real windows, with a Windows 11 caption drawn in the theme's colours (as WindowLook sets it).</summary>
public static class Shots
{
    private const int W = 1280, H = 800, Caption = 32;

    public static BitmapSource MainWindowShot(GoatApp app)
    {
        var w = new MainWindow(app);
        w.Model.Update(FakeYard.Snapshots(), FakeYard.TotalSpeed);
        w.Model.Selected = w.Model.Rows.First(r => r.Id == 14);
        // Chris can drag the Name column wider; at 1280 there is room for it.
        var columns = ((GridView)((ListView)w.FindName("List")).View).Columns;
        columns[0].Width = 300;
        columns[4].Width = 235;
        // With a PIN set the node reads "Private"; this app has no vault, so it would offer the setup instead.
        ((TextBlock)w.FindName("PrivateLabel")).Text = "Private";
        var client = Client(w, W, H - Caption);
        return Framed(app, w.Title, client, closeOnly: false, rounded: false);
    }

    public static BitmapSource Catch(GoatApp app)
    {
        var name = "LibreOffice_26.2.1_Win_x86-64.msi";
        var url = new Uri($"{FakeYard.Mirror}/libreoffice/stable/26.2.1/win/x86_64/{name}");
        var req = new CatchRequest(url, null, null, name, 369_098_752, "application/x-msi", null, null, null, false);
        var w = new CatchWindow(req, isPrivate: false, app.Manager, FakeYard.Settings);
        var box = Framed(app, w.Title, Client(w, (int)w.Width, null), closeOnly: true, rounded: true);

        var page = Browser(url);
        var shot = new Grid { Width = W, Height = H };
        shot.Children.Add(new Image { Source = page });
        shot.Children.Add(new Image
        {
            Source = box,
            Width = box.PixelWidth,
            Height = box.PixelHeight,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness((W - box.PixelWidth) / 2, 250, 0, 0),
            Effect = new DropShadowEffect { BlurRadius = 36, ShadowDepth = 10, Direction = 270, Opacity = 0.42, Color = Colors.Black },
        });
        Program.Settle(shot, new Size(W, H));
        return Program.Render(shot, W, H);
    }

    /// <summary>Lays out the window's own template root (the window is never shown) and renders its client area.</summary>
    private static BitmapSource Client(Window w, int width, int? height)
    {
        w.ApplyTemplate();
        var root = (FrameworkElement)VisualTreeHelper.GetChild(w, 0);
        if (height == null)
        {
            root.Measure(new Size(width, double.PositiveInfinity));
            height = (int)Math.Ceiling(root.DesiredSize.Height);
        }
        Program.Settle(root, new Size(width, height.Value));
        return Program.Render(root, width, height.Value);
    }

    private static BitmapSource Framed(GoatApp app, string title, BitmapSource client, bool closeOnly, bool rounded)
    {
        var bg = (Brush)app.FindResource("Bg");
        var fg = (Brush)app.FindResource("Text");
        int w = client.PixelWidth, h = client.PixelHeight + Caption;
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            if (rounded) dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h), 8, 8));
            dc.DrawRectangle(bg, null, new Rect(0, 0, w, Caption));
            dc.DrawImage(GoatArt.Render(16), new Rect(12, 8, 16, 16));
            Text(dc, title, 38, Caption / 2.0, 12, fg, "Segoe UI");
            var glyphs = closeOnly ? new[] { "" } : ["", "", ""];
            for (var i = 0; i < glyphs.Length; i++)
            {
                var cx = w - 46 * (glyphs.Length - i) + 23;
                var t = Formatted(glyphs[i], 10, fg, "Segoe Fluent Icons");
                dc.DrawText(t, new Point(cx - t.Width / 2, (Caption - t.Height) / 2));
            }
            dc.DrawImage(client, new Rect(0, Caption, w, client.PixelHeight));
            if (rounded)
            {
                dc.Pop();
                dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(0x66, 0x5A, 0x5D, 0x62)), 1), new Rect(0.5, 0.5, w - 1, h - 1), 8, 8);
            }
        }
        return Program.Render(dv, w, h);
    }

    /// <summary>A plain, unbranded browser showing a mirror's directory listing: the page the catch box pops up over.</summary>
    private static BitmapSource Browser(Uri url)
    {
        var strip = new SolidColorBrush(Color.FromRgb(0xDF, 0xE1, 0xE5));
        var white = Brushes.White;
        var ink = new SolidColorBrush(Color.FromRgb(0x20, 0x21, 0x24));
        var dim = new SolidColorBrush(Color.FromRgb(0x5F, 0x63, 0x68));
        var pill = new SolidColorBrush(Color.FromRgb(0xF1, 0xF3, 0xF4));
        var link = new SolidColorBrush(Color.FromRgb(0x1A, 0x55, 0xB8));
        var rule = new SolidColorBrush(Color.FromRgb(0xE3, 0xE5, 0xE8));
        const string ui = "Segoe UI", icons = "Segoe Fluent Icons";

        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(white, null, new Rect(0, 0, W, H));
            // Tab strip with one tab and the window buttons.
            dc.DrawRectangle(strip, null, new Rect(0, 0, W, 42));
            dc.DrawRoundedRectangle(white, null, new Rect(10, 7, 250, 42), 8, 8);
            dc.DrawRoundedRectangle(rule, null, new Rect(22, 17, 16, 16), 3, 3);
            Text(dc, "Index of /libreoffice/stable/…", 46, 25, 12, ink, ui);
            Text(dc, "", 238, 25, 9, dim, icons);
            Text(dc, "", 276, 25, 11, dim, icons);
            foreach (var (g, x) in new[] { ("", W - 115), ("", W - 69), ("", W - 23) })
                Text(dc, g, x - 5, 21, 10, ink, icons);
            // Toolbar: back, forward, reload, address, menu.
            dc.DrawRectangle(white, null, new Rect(0, 42, W, 44));
            Text(dc, "", 16, 64, 14, dim, icons);
            Text(dc, "", 50, 64, 14, rule, icons);
            Text(dc, "", 84, 64, 14, dim, icons);
            dc.DrawRoundedRectangle(pill, null, new Rect(118, 49, W - 180, 30), 15, 15);
            Text(dc, "", 134, 64, 12, dim, icons);
            Text(dc, url.Host, 158, 64, 14, ink, ui);
            var host = Formatted(url.Host, 14, ink, ui);
            Text(dc, url.AbsolutePath[..(url.AbsolutePath.LastIndexOf('/') + 1)], 158 + host.Width, 64, 14, dim, ui);
            Text(dc, "", W - 40, 64, 14, dim, icons);
            dc.DrawRectangle(rule, null, new Rect(0, 86, W, 1));

            // The page: a plain directory index.
            var x0 = 72.0;
            Text(dc, "Index of /libreoffice/stable/26.2.1/win/x86_64/", x0, 140, 28, ink, ui, FontWeights.SemiBold);
            double y = 200, cDate = 640, cSize = 860;
            Text(dc, "Name", x0, y, 14, dim, ui, FontWeights.SemiBold);
            Text(dc, "Last modified", cDate, y, 14, dim, ui, FontWeights.SemiBold);
            Text(dc, "Size", cSize, y, 14, dim, ui, FontWeights.SemiBold);
            dc.DrawRectangle(rule, null, new Rect(x0, y + 16, cSize + 80 - x0, 1));
            var rows = new (string Name, string Date, string Size)[]
            {
                ("Parent directory/", "", "-"),
                ("LibreOffice_26.2.1_Win_x86-64.msi", "2026-12-04 09:12", "352M"),
                ("LibreOffice_26.2.1_Win_x86-64.msi.asc", "2026-12-04 09:12", "833"),
                ("LibreOffice_26.2.1_Win_x86-64.msi.sha256", "2026-12-04 09:12", "99"),
                ("LibreOffice_26.2.1_Win_x86-64_helppack_en-US.msi", "2026-12-04 09:14", "2.6M"),
                ("LibreOffice_26.2.1_Win_x86-64_sdk.msi", "2026-12-04 09:15", "92M"),
                ("LibreOffice_26.2.1_Win_aarch64.msi", "2026-12-04 09:19", "341M"),
                ("LibreOffice_26.2.1_Win_aarch64.msi.asc", "2026-12-04 09:19", "833"),
                ("LibreOffice_26.2.1_Win_aarch64.msi.sha256", "2026-12-04 09:19", "100"),
                ("LibreOffice_26.2.1_Win_x86.msi", "2026-12-04 09:22", "318M"),
                ("LibreOffice_26.2.1_Win_x86.msi.asc", "2026-12-04 09:22", "833"),
                ("LibreOffice_26.2.1_Win_x86.msi.sha256", "2026-12-04 09:22", "96"),
                ("SHA256SUMS", "2026-12-04 09:25", "1.1K"),
            };
            y += 42;
            foreach (var (n, d, s) in rows)
            {
                var t = Text(dc, n, x0, y, 15, link, ui);
                dc.DrawRectangle(link, null, new Rect(x0, y + t.Height / 2 - 2, t.Width, 1)); // underline
                Text(dc, d, cDate, y, 15, ink, ui);
                Text(dc, s, cSize, y, 15, ink, ui);
                y += 34;
            }
        }
        return Program.Render(dv, W, H);
    }

    private static FormattedText Formatted(string s, double size, Brush b, string font, FontWeight? weight = null) =>
        new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily(font), FontStyles.Normal, weight ?? FontWeights.Normal, FontStretches.Normal), size, b, 1.0);

    /// <summary>Draws one line, vertically centred on <paramref name="midY"/>.</summary>
    private static FormattedText Text(DrawingContext dc, string s, double x, double midY, double size, Brush b, string font, FontWeight? weight = null)
    {
        var t = Formatted(s, size, b, font, weight);
        dc.DrawText(t, new Point(x, midY - t.Height / 2));
        return t;
    }
}
