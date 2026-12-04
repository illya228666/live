using ArtificialLife.Core;

namespace ArtificialLife.Modules.Garden;

/// <summary>Read-only habitat samples, using the same heat and density rule as live growth.</summary>
internal static class FloraHabitat
{
    internal const double MatureMass = 0.85, Spacing = 5, CrowdingRadius = 7;
    private const int Side = 32;

    internal static double Suitability(double heat, int neighbors) =>
        Math.Clamp(1 - heat / 32, 0.05, 1) / (1 + neighbors * 0.3);

    internal static double HeatAt(Position at, Position source, double strength, double radius)
    {
        double distance = at.DistanceTo(source);
        return strength * Math.Exp(-distance * distance / (2 * radius * radius));
    }

    internal static IEnumerable<KeyValuePair<string, double>> Measure(RuntimeFrame frame, double growth, double maintenance, double moistureStrength = 0)
    {
        var plants = frame.Entities.Where(e => e.Components.ContainsKey(RuntimeFlora.Plant)).ToArray();
        var masses = plants.Select(e => e.Components[RuntimeFlora.Plant].Read<double>("biomass")).ToArray();
        var emitters = frame.Entities.Where(e => e.Components.ContainsKey("temperature.emitter"))
            .Select(e => (e.Position, Strength: e.Components["temperature.emitter"].Read<double>("strength"),
                Radius: e.Components["temperature.emitter"].Read<double>("radius"))).ToArray();
        double maximumUptake = frame.ModuleState.TryGetValue(RuntimeSoil.Id, out var soil)
            ? soil.Read<double>("uptakePerSecond") : 0;
        var moisture = moistureStrength > 0 && maximumUptake > 0 ? FloraMoisture.Create(frame.Entities
            .Where(e => e.Components.ContainsKey(FloraMoisture.Ground))
            .Select(e => (e.Position, e.Components[FloraMoisture.Ground].Read<double>("wetness")))) : null;
        int open = 0, viable = 0, heatBlocked = 0;
        for (int iy = 0; iy < Side; iy++)
        for (int ix = 0; ix < Side; ix++)
        {
            var at = new Position(frame.Width * (ix + 0.5) / Side, frame.Height * (iy + 0.5) / Side);
            int neighbors = 0;
            bool occupied = false;
            foreach (var plant in plants)
            {
                double dx = plant.Position.X - at.X, dy = plant.Position.Y - at.Y;
                double distanceSquared = dx * dx + dy * dy;
                if (distanceSquared < Spacing * Spacing) { occupied = true; break; }
                if (distanceSquared < CrowdingRadius * CrowdingRadius) neighbors++;
            }
            if (occupied) continue;
            open++;
            double heat = 0;
            foreach (var source in emitters) heat += HeatAt(at, source.Position, source.Strength, source.Radius);
            double localLimit = maximumUptake * FloraMoisture.UptakeFactor(moisture?.At(at) ?? 0.5, moistureStrength);
            double bestCase = growth * Suitability(heat, neighbors) - maintenance + localLimit;
            if (bestCase > 0) viable++;
            else if (growth * Suitability(0, neighbors) - maintenance + localLimit > 0) heatBlocked++;
        }
        // Positive only means possible with full root supply; it is not a prediction of establishment.
        return [
            KeyValuePair.Create("seedMaturePlants", (double)masses.Count(m => m >= MatureMass)),
            KeyValuePair.Create("maxPlantBiomass", masses.DefaultIfEmpty().Max()),
            KeyValuePair.Create("habitatSamples", (double)(Side * Side)),
            KeyValuePair.Create("openHabitatSamples", (double)open),
            KeyValuePair.Create("viableOpenHabitatAtFullUptake", (double)viable),
            KeyValuePair.Create("heatBlockedOpenHabitatAtFullUptake", (double)heatBlocked)
        ];
    }
}
