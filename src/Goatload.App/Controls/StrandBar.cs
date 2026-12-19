using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Goatload.Core.Downloads;

namespace Goatload.App.Controls;

/// <summary>
/// Progress as vertical strands, one per group of pieces, each filling bottom-up as its pieces land:
/// with many connections you see several fronts filling at once.
/// </summary>
public sealed class StrandBar : FrameworkElement
{
    private const double Pitch = 3, StrandWidth = 2, LabelWidth = 34;

    public static readonly DependencyProperty BitfieldProperty = Reg<string?>(nameof(Bitfield), null);
    public static readonly DependencyProperty NumPiecesProperty = Reg(nameof(NumPieces), 0);
    public static readonly DependencyProperty ProgressProperty = Reg(nameof(Progress), 0.0);
    public static readonly DependencyProperty ConnectionsProperty = Reg(nameof(Connections), 0);
    /// <summary>Running, Paused, Finished or Failed.</summary>
    public static readonly DependencyProperty StateProperty = Reg(nameof(State), "Paused");

    public string? Bitfield { get => (string?)GetValue(BitfieldProperty); set => SetValue(BitfieldProperty, value); }
    public int NumPieces { get => (int)GetValue(NumPiecesProperty); set => SetValue(NumPiecesProperty, value); }
    public double Progress { get => (double)GetValue(ProgressProperty); set => SetValue(ProgressProperty, value); }
    public int Connections { get => (int)GetValue(ConnectionsProperty); set => SetValue(ConnectionsProperty, value); }
    public string State { get => (string)GetValue(StateProperty); set => SetValue(StateProperty, value); }

    private static DependencyProperty Reg<T>(string name, T fallback) =>
        DependencyProperty.Register(name, typeof(T), typeof(StrandBar), new FrameworkPropertyMetadata(fallback, FrameworkPropertyMetadataOptions.AffectsRender));

    protected override Size MeasureOverride(Size available) => new(double.IsInfinity(available.Width) ? 160 : available.Width, 14);

    private Brush B(string key) => TryFindResource(key) as Brush ?? Brushes.Gray;

    protected override void OnRender(DrawingContext dc)
    {
        var h = ActualHeight;
        var showLabel = State == "Running" && Connections > 0;
        var barWidth = Math.Max(0, ActualWidth - (showLabel ? LabelWidth : 0));
        var count = (int)(barWidth / Pitch);
        if (count <= 0) return;

        if (State == "Finished")
        {
            dc.DrawRectangle(B("Hay"), null, new Rect(0, 0, count * Pitch - (Pitch - StrandWidth), h));
            return;
        }

        var buckets = NumPieces > 0 && Bitfield != null ? Math.Min(NumPieces, count) : count;
        double[] fill = NumPieces > 0 && Bitfield != null
            ? Strands.FromBitfield(Bitfield, NumPieces, buckets)
            : Enumerable.Range(0, buckets).Select(i => Math.Clamp(Progress * buckets - i, 0, 1)).ToArray();

        var full = State == "Failed" ? B("Barn") : B("Hay");
        var empty = B("Line");
        var strandPitch = barWidth / buckets;
        var strandWidth = Math.Max(1, strandPitch - (Pitch - StrandWidth));
        if (State == "Paused") dc.PushOpacity(0.55);
        for (var i = 0; i < buckets; i++)
        {
            var x = Math.Floor(i * strandPitch);
            dc.DrawRectangle(empty, null, new Rect(x, 0, strandWidth, h));
            var fh = Math.Round(fill[i] * h);
            if (fh > 0) dc.DrawRectangle(full, null, new Rect(x, h - fh, strandWidth, fh));
        }
        if (State == "Paused") dc.Pop();

        if (showLabel)
        {
            var text = new FormattedText($"{Connections}\u00d7", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface("Bahnschrift"), 12, B("TextDim"), VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(text, new Point(ActualWidth - text.Width, (h - text.Height) / 2));
        }
    }
}
