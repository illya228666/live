using ArtificialLife.Core;

namespace ArtificialLife.Modules.Garden;

/// <summary>Optional local sampler; the weather pack is not a mandatory flora dependency.</summary>
internal sealed class FloraMoisture(double[] xs, double[] ys, Dictionary<Position, double> cells)
{
    internal const string Ground = "water-cycle.ground";

    internal static FloraMoisture? Create(IEnumerable<(Position Position, double Wetness)> samples)
    {
        var cells = new Dictionary<Position, double>();
        foreach (var (position, wetness) in samples)
        {
            if (!double.IsFinite(wetness) || !double.IsFinite(position.X) || !double.IsFinite(position.Y) ||
                !cells.TryAdd(position, Math.Clamp(wetness, 0, 1))) return null;
        }
        if (cells.Count == 0) return null;
        double[] xs = cells.Keys.Select(p => p.X).Distinct().Order().ToArray();
        double[] ys = cells.Keys.Select(p => p.Y).Distinct().Order().ToArray();
        return cells.Count == (long)xs.Length * ys.Length ? new(xs, ys, cells) : null;
    }

    private static (double Low, double High, double T) Bracket(double[] axis, double value)
    {
        int upper = Array.BinarySearch(axis, value);
        if (upper >= 0) return (axis[upper], axis[upper], 0);
        upper = ~upper;
        if (upper == 0) return (axis[0], axis[0], 0);
        if (upper == axis.Length) return (axis[^1], axis[^1], 0);
        double lo = axis[upper - 1], hi = axis[upper];
        return (lo, hi, (value - lo) / (hi - lo));
    }

    internal double At(Position at)
    {
        var (x0, x1, tx) = Bracket(xs, at.X);
        var (y0, y1, ty) = Bracket(ys, at.Y);
        double low = cells[new(x0, y0)] * (1 - tx) + cells[new(x1, y0)] * tx;
        double high = cells[new(x0, y1)] * (1 - tx) + cells[new(x1, y1)] * tx;
        return low * (1 - ty) + high * ty;
    }

    internal static double UptakeFactor(double wetness, double strength) => 1 + strength * (2 * wetness - 1);
}
