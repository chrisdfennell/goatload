using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Goatload.App;

/// <summary>The goat mark: one side-on goat head with a swept-back horn, drawn on a 64x64 grid.</summary>
public static class GoatArt
{
    public static Geometry Mark { get; } = Build();

    private static Geometry Build()
    {
        // Head facing left: snout, forehead, poll, neck, throat, chin.
        var head = Geometry.Parse("M 7,35 C 9,28 17,21 28,19 C 35,18 41,19 45,23 L 50,33 L 52,54 L 37,56 C 35,48 31,43 25,43 C 19,43 14,43 11,41 C 8,40 6,38 7,35 Z");
        // Horn sweeping back over the head, tip curling down.
        var horn = Geometry.Parse("M 29,21 C 30,10 42,3 53,6 C 59,8 62,14 60,21 C 57,15 50,11 43,13 C 38,15 36,18 37,22 Z");
        // Ear flicking out behind the horn.
        var ear = Geometry.Parse("M 43,27 C 49,24 57,25 63,30 C 57,33 50,33 45,31 Z");
        // Beard under the chin.
        var beard = Geometry.Parse("M 19,42 L 23,53 L 27,42 Z");
        var eye = new EllipseGeometry(new Point(31, 28), 2.4, 2.4);
        var nostril = new EllipseGeometry(new Point(11, 35), 1.1, 1.1);

        Geometry g = head;
        foreach (var part in new Geometry[] { horn, ear, beard })
            g = Geometry.Combine(g, part, GeometryCombineMode.Union, null);
        g = Geometry.Combine(g, eye, GeometryCombineMode.Exclude, null);
        g = Geometry.Combine(g, nostril, GeometryCombineMode.Exclude, null);
        g.Freeze();
        return g;
    }

    /// <summary>Renders the mark: hay-gold goat on a barn-red stamped square.</summary>
    public static BitmapSource Render(int size, Color? background = null)
    {
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            var barn = new SolidColorBrush(background ?? Color.FromRgb(0x9B, 0x33, 0x28));
            var hay = new SolidColorBrush(Color.FromRgb(0xD8, 0xA9, 0x3E));
            var r = size * 0.14;
            dc.DrawRoundedRectangle(barn, null, new Rect(0, 0, size, size), r, r);
            var pad = size * 0.08;
            var scale = (size - 2 * pad) / 64.0;
            dc.PushTransform(new TransformGroup { Children = { new ScaleTransform(scale, scale), new TranslateTransform(pad, pad) } });
            dc.DrawGeometry(hay, null, Mark);
            dc.Pop();
        }
        var bmp = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(dv);
        bmp.Freeze();
        return bmp;
    }

    private static byte[] Png(BitmapSource src)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(src));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    /// <summary>--export-art: goatload.ico (PNG entries 16-256), the extension's icon PNGs and the 300x300 store logo (goat on Dusk).</summary>
    public static void Export(string dir)
    {
        Directory.CreateDirectory(dir);
        foreach (var s in new[] { 16, 32, 48, 128 })
            File.WriteAllBytes(Path.Combine(dir, $"icon{s}.png"), Png(Render(s)));

        File.WriteAllBytes(Path.Combine(dir, "store-logo-300.png"), Png(Render(300, Color.FromRgb(0x1E, 0x20, 0x23))));

        var sizes = new[] { 16, 24, 32, 48, 256 };
        var images = sizes.Select(s => Png(Render(s))).ToArray();
        using var ico = new BinaryWriter(File.Create(Path.Combine(dir, "goatload.ico")));
        ico.Write((short)0); ico.Write((short)1); ico.Write((short)sizes.Length);
        var offset = 6 + 16 * sizes.Length;
        for (var i = 0; i < sizes.Length; i++)
        {
            ico.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
            ico.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
            ico.Write((byte)0); ico.Write((byte)0);
            ico.Write((short)1); ico.Write((short)32);
            ico.Write(images[i].Length); ico.Write(offset);
            offset += images[i].Length;
        }
        foreach (var img in images) ico.Write(img);
    }
}
