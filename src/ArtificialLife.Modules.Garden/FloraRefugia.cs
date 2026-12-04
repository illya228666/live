using ArtificialLife.Core;

namespace ArtificialLife.Modules.Garden;

/// <summary>Consumes the optional refugia component, with no dependency on its assembly.</summary>
internal static class FloraRefugia
{
    internal const string Field = "seed-refugia.cooling";
    internal const string EstablishingUntil = "establishingUntilAge";
    internal const int EstablishmentSteps = 200;

    internal static double EstablishmentCooling(long age, ComponentData plant)
    {
        long remaining = plant.Read<long>(EstablishingUntil) - age;
        return Math.Clamp((double)remaining / EstablishmentSteps, 0, 1);
    }

    internal static double HeatAfterCooling(Position at, double heat, (Position Position, double Range, double Relief)[] cells)
    {
        if (heat <= 0 || cells.Length == 0) return heat;
        double weighted = 0, influence = 0;
        foreach (var (position, range, relief) in cells)
        {
            if (range <= 0 || !double.IsFinite(relief)) continue;
            double distance = at.DistanceTo(position);
            if (distance >= range) continue;
            double edge = 1 - distance / range;
            double weight = edge * edge;
            influence += weight;
            weighted += weight * relief;
        }
        // Uncovered locations smoothly return to zero rather than carrying a single cell's full relief.
        double cooling = Math.Min(heat * 0.35, weighted / Math.Max(0.25, influence));
        return heat - Math.Max(0, cooling);
    }
}
