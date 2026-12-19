namespace Goatload.Core.Downloads;

/// <summary>
/// Turns aria2's piece bitfield into strand fill levels. aria2 reports which pieces are done, not where each
/// connection is, so parallel pulls show as several fronts filling the bar at once.
/// </summary>
public static class Strands
{
    /// <param name="hexBitfield">aria2's bitfield: hex, most significant bit first = piece 0.</param>
    public static double[] FromBitfield(string? hexBitfield, int numPieces, int buckets)
    {
        if (buckets <= 0) return [];
        var fill = new double[buckets];
        if (string.IsNullOrEmpty(hexBitfield) || numPieces <= 0) return fill;

        for (var b = 0; b < buckets; b++)
        {
            var start = (int)((long)b * numPieces / buckets);
            var end = Math.Max(start + 1, (int)((long)(b + 1) * numPieces / buckets));
            end = Math.Min(end, numPieces);
            var done = 0;
            for (var p = start; p < end; p++)
                if (IsDone(hexBitfield, p)) done++;
            fill[b] = end > start ? (double)done / (end - start) : 0;
        }
        return fill;
    }

    private static bool IsDone(string hex, int piece)
    {
        var i = piece / 4;
        if (i >= hex.Length) return false;
        var nibble = Convert.ToInt32(char.IsAsciiHexDigit(hex[i]) ? hex[i].ToString() : "0", 16);
        return (nibble & (8 >> (piece % 4))) != 0;
    }
}
