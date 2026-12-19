using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Goatload.App;

namespace Goatload.StoreArt;

/// <summary>
/// Promo tiles: the hauling yard after sundown in flat, screen-printed bands (Dusk's graphite, barn-red and hay-gold),
/// with the goat mark and the word stamped on like a crate stencil.
/// </summary>
public static class Promo
{
    private static readonly Color Barn = Color.FromRgb(0x9B, 0x33, 0x28);
    private static readonly Color Hay = Color.FromRgb(0xD8, 0xA9, 0x3E);
    private static readonly Color Cream = Color.FromRgb(0xE9, 0xE3, 0xD6);
    private static readonly FontFamily Label = new("Bahnschrift SemiBold SemiCondensed");

    // Little text on the small tile, as Chrome asks: the mark and the word.
    public static BitmapSource Tile() => Draw(440, 280, horizon: 222, (dc, rnd) =>
    {
        Mark(dc, new Rect(30, 42, 78, 78), rnd);
        Word(dc, "Goatload", new Point(124, 112), 80, rnd);
    }, yardScale: 0.42, yardX: 250);

    public static BitmapSource Marquee() => Draw(1400, 560, horizon: 484, (dc, rnd) =>
    {
        Mark(dc, new Rect(96, 126, 156, 156), rnd);
        Word(dc, "Goatload", new Point(288, 266), 172, rnd);
        Caption(dc, "Downloads, hauled home.", new Point(296, 346), 42);
    }, yardScale: 1.1, yardX: 890);

    /// <summary>Chrome's rule: 96x96 art centred on a transparent 128x128 canvas.</summary>
    public static BitmapSource ChromeIcon()
    {
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen()) dc.DrawImage(GoatArt.Render(96), new Rect(16, 16, 96, 96));
        return Program.Render(dv, 128, 128);
    }

    private static BitmapSource Draw(int w, int h, double horizon, Action<DrawingContext, Random> front, double yardScale, double yardX)
    {
        var rnd = new Random(26);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            // Sky: hard-edged bands, darkest overhead, barn-red light low on the horizon.
            var bands = new[] { "#17191B", "#1B1D20", "#1E2023", "#232327", "#2B2627", "#382826", "#4A2C25", "#5E3124" };
            var bandH = horizon / bands.Length;
            for (var i = 0; i < bands.Length; i++)
                dc.DrawRectangle(Brush(bands[i]), null, new Rect(0, Math.Floor(i * bandH), w, Math.Ceiling(bandH) + 1));
            // Far tree line in rounded clumps, then the yard.
            var treeInk = Brush("#191A1C");
            for (var x = -10.0; x <= w + 10; x += (18 + rnd.NextDouble() * 22) * (0.5 + yardScale * 0.5))
                dc.DrawEllipse(treeInk, null, new Point(x, horizon), (14 + rnd.NextDouble() * 16) * (0.5 + yardScale * 0.5), (7 + rnd.NextDouble() * 14) * (0.5 + yardScale * 0.5));
            dc.DrawRectangle(Brush("#141517"), null, new Rect(0, horizon, w, h - horizon));

            dc.PushTransform(new TranslateTransform(yardX, horizon));
            dc.PushTransform(new ScaleTransform(yardScale, yardScale));
            Yard(dc);
            dc.Pop();
            dc.Pop();

            front(dc, rnd);
        }
        return Program.Render(dv, w, h);
    }

    /// <summary>Barn, fence and a wagon stacked with square bales, drawn on a ground line at y = 0, about 540 wide.</summary>
    private static void Yard(DrawingContext dc)
    {
        var barnDark = Brush("#6E241D");
        // Barn: gambrel roof.
        var barn = Geometry.Parse("M 250,0 L 250,-150 L 285,-215 L 375,-255 L 465,-215 L 500,-150 L 500,0 Z");
        dc.DrawGeometry(barnDark, null, barn);
        dc.DrawGeometry(Brush("#2B1B18"), null, Geometry.Parse("M 240,-148 L 282,-222 L 375,-264 L 468,-222 L 510,-148 L 500,-150 L 465,-215 L 375,-255 L 285,-215 L 250,-150 Z"));
        // Lit hay loft door, the one warm light in the yard.
        dc.DrawRectangle(new SolidColorBrush(Hay), null, new Rect(350, -205, 50, 52));
        // Big doors with the cross braces.
        var door = new Rect(318, -110, 114, 110);
        dc.DrawRectangle(Brush("#5A1E18"), null, door);
        var brace = new Pen(Brush("#8A3A2E"), 5);
        dc.DrawRectangle(null, brace, door);
        dc.DrawLine(brace, door.TopLeft, new Point(door.Left + 57, 0));
        dc.DrawLine(brace, new Point(door.Left + 57, door.Top), door.BottomLeft);
        dc.DrawLine(brace, new Point(door.Left + 57, door.Top), door.BottomRight);
        dc.DrawLine(brace, door.TopRight, new Point(door.Left + 57, 0));
        dc.DrawLine(brace, new Point(door.Left + 57, door.Top), new Point(door.Left + 57, 0));

        // Fence running off to the left.
        var post = Brush("#232427");
        for (var x = -380.0; x < 250; x += 58)
            dc.DrawRectangle(post, null, new Rect(x, -46, 7, 46));
        dc.DrawRectangle(post, null, new Rect(-380, -40, 630, 5));
        dc.DrawRectangle(post, null, new Rect(-380, -22, 630, 5));

        // Flatbed wagon in front of the fence, loaded with bales.
        var bale = new SolidColorBrush(Hay);
        var baleShade = Brush("#A27A2A");
        var twine = new Pen(Brush("#7A5A1E"), 2);
        double bedY = -44, bx = 0;
        for (var row = 0; row < 3; row++)
            for (var i = 0; i < 4 - row; i++)
            {
                var r = new Rect(bx + 12 + row * 28 + i * 56, bedY - 30 * (row + 1), 54, 28);
                dc.DrawRectangle((row + i) % 2 == 0 ? bale : baleShade, null, r);
                dc.DrawLine(twine, new Point(r.Left + 16, r.Top), new Point(r.Left + 16, r.Bottom));
                dc.DrawLine(twine, new Point(r.Right - 16, r.Top), new Point(r.Right - 16, r.Bottom));
            }
        dc.DrawRectangle(Brush("#2E2F33"), null, new Rect(bx, bedY, 250, 12));
        dc.DrawRectangle(Brush("#2E2F33"), null, new Rect(bx - 60, bedY + 4, 64, 5)); // tongue
        var wheel = Brush("#101113");
        var hub = Brush("#3A3D42");
        foreach (var cx in new[] { bx + 50, bx + 200 })
        {
            dc.DrawEllipse(wheel, null, new Point(cx, -17), 17, 17);
            dc.DrawEllipse(hub, null, new Point(cx, -17), 5, 5);
        }
    }

    /// <summary>The goat on a barn-red square, inked like a rubber stamp: worn specks and a slight tilt.</summary>
    private static void Mark(DrawingContext dc, Rect r, Random rnd)
    {
        var square = new RectangleGeometry(new Rect(0, 0, 64, 64), 9, 9);
        var goat = GoatArt.Mark.Clone();
        goat.Transform = new TransformGroup { Children = { new ScaleTransform(0.84, 0.84), new TranslateTransform(5.1, 5.1) } };
        var bounds = new Rect(0, 0, 64, 64);
        dc.PushTransform(new TransformGroup { Children = { new RotateTransform(-4, 32, 32), new ScaleTransform(r.Width / 64, r.Height / 64), new TranslateTransform(r.X, r.Y) } });
        dc.DrawGeometry(new SolidColorBrush(Barn), null, Worn(square, bounds, rnd, 70, 0.9));
        dc.DrawGeometry(new SolidColorBrush(Hay), null, Worn(goat, bounds, rnd, 50, 0.7));
        dc.Pop();
    }

    /// <summary>The word cut as a stencil (bridges through the closed letters) and stamped in cream.</summary>
    private static void Word(DrawingContext dc, string word, Point origin, double size, Random rnd)
    {
        var ft = new FormattedText(word, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(Label, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), size, Brushes.White, 1.0);
        var top = new Point(origin.X, origin.Y - ft.Baseline);
        Geometry g = ft.BuildGeometry(top);
        var bridge = size * 0.045;
        for (var i = 0; i < word.Length; i++)
        {
            if ("Goad".IndexOf(word[i]) < 0) continue;
            var cell = ft.BuildHighlightGeometry(top, i, 1).Bounds;
            var cx = cell.Left + cell.Width * (word[i] == 'G' ? 0.52 : word[i] == 'a' ? 0.40 : 0.46);
            g = Geometry.Combine(g, new RectangleGeometry(new Rect(cx - bridge / 2, cell.Top, bridge, cell.Height)), GeometryCombineMode.Exclude, null);
        }
        var bounds = g.Bounds;
        dc.PushTransform(new RotateTransform(-1.2, bounds.Left, bounds.Bottom));
        dc.DrawGeometry(new SolidColorBrush(Cream), null, Worn(g, bounds, rnd, (int)(bounds.Width * bounds.Height / 260), size / 64));
        dc.Pop();
    }

    private static void Caption(DrawingContext dc, string text, Point origin, double size)
    {
        var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(Label, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), size, new SolidColorBrush(Hay), 1.0);
        dc.DrawText(ft, new Point(origin.X, origin.Y - ft.Baseline));
    }

    /// <summary>Knocks small specks and scuffs out of a shape, the way ink misses on a worn stamp.</summary>
    private static Geometry Worn(Geometry shape, Rect area, Random rnd, int specks, double scale)
    {
        var holes = new GeometryGroup();
        for (var i = 0; i < specks; i++)
        {
            var p = new Point(area.Left + rnd.NextDouble() * area.Width, area.Top + rnd.NextDouble() * area.Height);
            var rad = (0.25 + rnd.NextDouble() * rnd.NextDouble() * 1.1) * scale;
            holes.Children.Add(i % 9 == 0
                ? new EllipseGeometry(p, rad * 4, rad * 0.35) // a scuff
                : new EllipseGeometry(p, rad, rad * (0.7 + rnd.NextDouble() * 0.3)));
        }
        return Geometry.Combine(shape, holes, GeometryCombineMode.Exclude, null);
    }

    private static SolidColorBrush Brush(string hex) => new((Color)ColorConverter.ConvertFromString(hex));
}
