using ArtificialLife.Core;

namespace ArtificialLife.Modules.Garden;

/// <summary>Read-only habitat samples, using the same heat and density rule as live growth.</summary>
internal static class FloraHabitat
{
    internal const double MatureMass = 0.85, Spacing = 5, CrowdingRadius = 7;
    private const int Side = 32;

    internal static double Suitability(double heat, int neighbors) =>
        ThermalShare(heat) / (1 + neighbors * 0.3);

    internal static double ThermalShare(double heat) => Math.Clamp(1 - heat / 32, 0.05, 1);

    internal static double LightShare(int neighbors, double shade, double strength, double blend) =>
        1 / (1 + (1 - blend) * neighbors * 0.3 + blend * strength * shade);

    internal static double HeatAt(Position at, Position source, double strength, double radius)
    {
        double distance = at.DistanceTo(source);
        return strength * Math.Exp(-distance * distance / (2 * radius * radius));
    }

    internal static IEnumerable<KeyValuePair<string, double>> Measure(RuntimeFrame frame, double growth, double maintenance,
        double seedSpacing = Spacing, double crowdingRadius = CrowdingRadius,
        bool heritable = false, int maximumPlants = int.MaxValue, double shadeStrength = 0, double canopyBlend = 0,
        double seedMaturityMass = MatureMass)
    {
        var plants = frame.Entities.Where(e => e.Components.ContainsKey(RuntimeFlora.Plant)).ToArray();
        var masses = plants.Select(e => e.Components[RuntimeFlora.Plant].Read<double>("biomass")).ToArray();
        var emitters = frame.Entities.Where(e => e.Components.ContainsKey("temperature.emitter"))
            .Select(e => (e.Position, Strength: e.Components["temperature.emitter"].Read<double>("strength"),
                Radius: e.Components["temperature.emitter"].Read<double>("radius"))).ToArray();
        double maximumUptake = frame.ModuleState.TryGetValue(RuntimeSoil.Id, out var soil)
            ? soil.Read<double>("uptakePerSecond") : 0;
        var recruitment = new FloraRecruitment(plants, heritable, maximumPlants, seedMaturityMass);
        var neighborhood = new FloraNeighborhood(Math.Max(seedSpacing, crowdingRadius));
        foreach (var plant in plants.OrderBy(p => p.Id))
            neighborhood.Add(plant.Id, plant.Position, plant.Components[RuntimeFlora.Plant].Read<double>("biomass"));
        int open = 0, viable = 0, heatBlocked = 0, matureReach = 0, readyReach = 0, viableAndReady = 0;
        double minimumCooling = double.PositiveInfinity;
        for (int iy = 0; iy < Side; iy++)
        for (int ix = 0; ix < Side; ix++)
        {
            var at = new Position(frame.Width * (ix + 0.5) / Side, frame.Height * (iy + 0.5) / Side);
            if (neighborhood.Occupied(at, seedSpacing)) continue;
            var (neighbors, shade) = neighborhood.Competition(at, 0, crowdingRadius);
            double light = LightShare(neighbors, shade, shadeStrength, canopyBlend);
            open++;
            double heat = 0;
            foreach (var source in emitters) heat += HeatAt(at, source.Position, source.Strength, source.Radius);
            var (reachable, ready) = recruitment.ReachAt(at);
            if (reachable) matureReach++;
            if (ready) readyReach++;
            double bestCase = growth * (canopyBlend == 0 ? Suitability(heat, neighbors) : ThermalShare(heat) * light) - maintenance + maximumUptake;
            if (bestCase > 0)
            {
                viable++;
                if (ready) viableAndReady++;
            }
            else if (growth * light - maintenance + maximumUptake > 0)
            {
                heatBlocked++;
                double threshold = 32 * (1 - (maintenance - maximumUptake) / (growth * light));
                minimumCooling = Math.Min(minimumCooling, Math.Max(0, heat - threshold));
            }
        }
        // Positive only means possible with full root supply; it is not a prediction of establishment.
        return [
            KeyValuePair.Create("seedMaturePlants", (double)recruitment.MatureParents),
            KeyValuePair.Create("seedReadyParents", (double)recruitment.ReadyParents),
            KeyValuePair.Create("seedCapacityLimited", (double)recruitment.CapacityLimited),
            KeyValuePair.Create("seedOpenReachMature", (double)matureReach),
            KeyValuePair.Create("seedOpenReachReady", (double)readyReach),
            KeyValuePair.Create("seedViableReachReady", (double)viableAndReady),
            KeyValuePair.Create("minCoolingForHeatBlockedSite", double.IsFinite(minimumCooling) ? minimumCooling : 0),
            KeyValuePair.Create("maxPlantBiomass", masses.DefaultIfEmpty().Max()),
            KeyValuePair.Create("habitatSamples", (double)(Side * Side)),
            KeyValuePair.Create("openHabitatSamples", (double)open),
            KeyValuePair.Create("viableOpenHabitatAtFullUptake", (double)viable),
            KeyValuePair.Create("heatBlockedOpenHabitatAtFullUptake", (double)heatBlocked)
        ];
    }
}
