using ArtificialLife.Core;

namespace ArtificialLife.Modules.Garden;

/// <summary>Edible, heat-sensitive colonies; every clock, seed and growth value travels with the world.</summary>
public sealed class RuntimeFlora : IRuntimeModule
{
    public const string Plant = "flora.plant";
    private const string InheritedCap = "dispersalMaximumPlants";
    private int maximumPlants;
    private bool heritableDispersal, useInheritedCap;
    private double growthPerSecond, maintenancePerSecond, seedIntervalSeconds, seedAllocationFraction, seedProtectedMass;

    public void Register(ModuleBuilder builder)
    {
        heritableDispersal = builder.Settings.Boolean("heritableDispersal");
        maximumPlants = builder.Settings.Integer("maximumPlants", heritableDispersal ? int.MaxValue : 48);
        useInheritedCap = heritableDispersal && builder.Settings.Integer("maximumPlants", 0) == 0;
        growthPerSecond = builder.Settings.Number("growthPerSecond", 0.018);
        maintenancePerSecond = builder.Settings.Number("maintenancePerSecond", 0.006);
        seedIntervalSeconds = builder.Settings.Number("seedIntervalSeconds", 24);
        seedAllocationFraction = builder.Settings.Number("seedAllocationFraction", 0);
        seedProtectedMass = builder.Settings.Number("seedProtectedMass", 0.76);
        if (!double.IsFinite(seedAllocationFraction) || seedAllocationFraction is < 0 or > 1 ||
            !double.IsFinite(seedProtectedMass) || seedProtectedMass is <= 0 or >= 1 ||
            (seedAllocationFraction > 0 && !heritableDispersal))
            throw new InvalidDataException("A seed allocation fraction in [0,1] requires heritable dispersal when enabled, and a protected mass between 0 and 1.");
        if (maximumPlants < 1 || !double.IsFinite(growthPerSecond) || growthPerSecond <= 0 ||
            !double.IsFinite(maintenancePerSecond) || maintenancePerSecond < 0 ||
            !double.IsFinite(seedIntervalSeconds) || seedIntervalSeconds <= 0)
            throw new InvalidDataException("Invalid flora settings.");
        builder.Components.Add(new(Plant, 1, (_, e) => e.Components.ContainsKey("food.apple"), (_, _, data) =>
        {
            data.Write("biomass", 0.2);
            data.Write("seedInSeconds", seedIntervalSeconds);
            if (heritableDispersal) data.Write(FloraDispersal.TraitKey, 0.0);
            if (seedAllocationFraction > 0) data.Write(FloraSeedBudget.Reserve, 0.0);
        }));
        builder.Systems.Add(new("flora.grow", Update, ["food.spawn"]));
        builder.Metrics.Add(frame =>
        {
            var plants = frame.Entities.Where(e => e.Components.ContainsKey(Plant)).Select(e => e.Components[Plant]).ToArray();
            // A newborn has no rate until it participates in growth. Biomass reflects all systems in the frame.
            var declining = plants.Where(data => data.Read<double>("netGrowthPerSecond") < 0).ToArray();
            return new[] { KeyValuePair.Create("plants", (double)plants.Length),
                KeyValuePair.Create("biomass", plants.Sum(data => data.Read<double>("biomass"))),
                KeyValuePair.Create("seedlings", (double)frame.ModuleState["flora"].Read<long>("seedlings")),
                KeyValuePair.Create("exhaustionDeaths", (double)frame.ModuleState["flora"].Read<long>("exhaustionDeaths")),
                KeyValuePair.Create("decliningPlants", (double)declining.Length),
                KeyValuePair.Create("decliningBiomass", declining.Sum(data => data.Read<double>("biomass"))),
                // Lifetime spawns by food.spawn, including those before Flora; this never counts Flora seedlings.
                KeyValuePair.Create("foodSpawned", frame.ModuleState.TryGetValue("food", out var food) ? (double)food.Read<long>("spawned") : 0) };
        });
        if (heritableDispersal) builder.Metrics.Add(FloraDispersal.Measure);
        if (seedAllocationFraction > 0) builder.Metrics.Add(FloraSeedBudget.Measure);
    }

    public void Migrate(RuntimeWorld world, ModuleManifest? previous)
    {
        var state = world.State("flora");
        if (seedAllocationFraction <= 0 && world.Entities.Any(e => e.Components.TryGetValue(Plant, out var plant) && plant.Values.ContainsKey(FloraSeedBudget.Reserve)))
        {
            var soil = world.ModuleState.TryGetValue(RuntimeSoil.Id, out var soilState) ? new SoilExchange(soilState, world.Options) : null;
            foreach (var e in world.Entities.Where(e => e.Components.ContainsKey(Plant)))
                FloraSeedBudget.Release(e.Require(Plant), state, soil, soil?.CellAt(e.Position) ?? 0, reabsorb: true);
            soil?.Commit();
        }
        if (seedAllocationFraction > 0)
        {
            foreach (var e in world.Entities.Where(e => e.Components.ContainsKey(Plant)))
            {
                var plant = e.Require(Plant);
                if (!plant.Values.ContainsKey(FloraSeedBudget.Reserve)) plant.Write(FloraSeedBudget.Reserve, 0.0);
            }
        }
        if (!heritableDispersal) return;
        if (useInheritedCap && previous is not null)
        {
            int previousCap = new RuntimeSettings(previous.Settings).Integer("maximumPlants", 0);
            if (previousCap > 0) state.Write(InheritedCap, previousCap);
        }
        FloraDispersal.Migrate(world);
    }

    private void Update(RuntimeWorld world)
    {
        var plants = world.Entities.Where(e => e.Components.ContainsKey(Plant)).ToArray();
        var emitters = world.Entities.Where(e => e.Components.ContainsKey("temperature.emitter")).ToArray();
        var survivors = new List<(RuntimeEntity Plant, double Biomass)>(plants.Length);
        var growth = new List<(RuntimeEntity Plant, double InitialMass, double Suitability, double NetGrowth, int SoilCell, double Demand)>(plants.Length);
        double dt = world.Options.TimeStep;
        var state = world.State("flora");
        var soil = world.ModuleState.TryGetValue(RuntimeSoil.Id, out var soilState) ? new SoilExchange(soilState, world.Options) : null;
        // Calculate crowding from the same initial plants for everyone, including neighbors dying this step.
        foreach (var plant in plants)
        {
            var data = plant.Require(Plant);
            double heat = emitters.Sum(e =>
            {
                var emitter = e.Require("temperature.emitter");
                double distance = plant.Position.DistanceTo(e.Position), radius = emitter.Read<double>("radius");
                return emitter.Read<double>("strength") * Math.Exp(-distance * distance / (2 * radius * radius));
            });
            int neighbors = plants.Count(e => e.Id != plant.Id && e.Position.DistanceTo(plant.Position) < 7);
            double suitability = Math.Clamp(1 - heat / 32, 0.05, 1) / (1 + neighbors * 0.3);
            double netGrowth = growthPerSecond * suitability - maintenancePerSecond;
            double initialMass = data.Read<double>("biomass");
            int cell = soil?.CellAt(plant.Position) ?? 0;
            double demand = soil is null ? 0 : Math.Min(soil.UptakeLimit, Math.Clamp(1 - (initialMass + netGrowth * dt), 0, 1));
            soil?.Claim(cell, demand);
            growth.Add((plant, initialMass, suitability, netGrowth, cell, demand));
        }

        foreach (var (plant, initialMass, suitability, netGrowth, cell, demand) in growth)
        {
            double uptake = soil?.Uptake(cell, demand) ?? 0;
            double potentialBiomass = initialMass + netGrowth * dt + uptake;
            double biomass = Math.Min(1, potentialBiomass);
            // At exhaustion only the available tissue was spent. Deletion adds no second deposit.
            soil?.Deposit(cell, Math.Min(maintenancePerSecond * dt, initialMass + growthPerSecond * suitability * dt + uptake));
            if (biomass <= 0)
            {
                if (seedAllocationFraction > 0)
                    FloraSeedBudget.Release(plant.Require(Plant), state, soil, cell, reabsorb: false);
                world.Entities.Remove(plant);
                state.Write("exhaustionDeaths", state.Read<long>("exhaustionDeaths") + 1);
                continue;
            }
            var data = plant.Require(Plant);
            data.Write("suitability", suitability);
            data.Write("netGrowthPerSecond", netGrowth + uptake / dt);
            if (plant.Components.TryGetValue(RuntimeSoil.Root, out var root))
                root.Write("uptakePerSecond", uptake / dt);
            if (seedAllocationFraction > 0)
                biomass = FloraSeedBudget.Allocate(data, state, initialMass, potentialBiomass, seedAllocationFraction, seedProtectedMass);
            survivors.Add((plant, biomass));
        }
        soil?.Commit();

        // All exhausted plants free their space and capacity before any seed is attempted.
        int count = survivors.Count;
        int cap = useInheritedCap ? state.Read<int>(InheritedCap, maximumPlants) : maximumPlants;
        foreach (var (plant, grownBiomass) in survivors)
        {
            var data = plant.Require(Plant);
            double biomass = grownBiomass;
            double remaining = data.Read<double>("seedInSeconds") - dt;
            bool canSeed = seedAllocationFraction > 0
                ? biomass >= seedProtectedMass && FloraSeedBudget.IsReady(data)
                : biomass >= 0.85;
            if (canSeed && remaining <= 0 && count < cap)
            {
                double angle = world.Random("flora") * Math.Tau;
                double sample = world.Random("flora");
                var dispersal = heritableDispersal ? FloraDispersal.Read(data) : default;
                double distance = heritableDispersal ? dispersal.Distance(sample) : 6 + sample * 8;
                var position = new Position(plant.Position.X + Math.Cos(angle) * distance, plant.Position.Y + Math.Sin(angle) * distance);
                bool inBounds = world.Contains(position);
                bool hasRoom = inBounds && world.Entities.All(e => !e.Components.ContainsKey(Plant) || e.Position.DistanceTo(position) >= 5);
                if (hasRoom)
                {
                    var seed = world.CreateEntity(position);
                    seed.Components["food.apple"] = new();
                    seed.Components["nutrition"] = new(); seed.Require("nutrition").Write("reduction", 0.2);
                    seed.Components["vision.appearance"] = new();
                    seed.Require("vision.appearance").Write("type", "vision.appearance.diamond.v1");
                    seed.Require("vision.appearance").Write("diameter", 2.0);
                    // In this mode the new colony occupies its position before the next seed attempt.
                    if (heritableDispersal) seed.Components[Plant] = dispersal.CreateOffspring(world, seedIntervalSeconds, distance);
                    count++;
                    state.Write("seedlings", state.Read<long>("seedlings") + 1);
                    if (seedAllocationFraction > 0)
                    {
                        seed.Require(Plant).Write(FloraSeedBudget.Reserve, 0.0);
                        FloraSeedBudget.Spend(data, state);
                    }
                    else biomass -= heritableDispersal ? FloraDispersal.SeedBudget : 0.18;
                }
                else if (seedAllocationFraction > 0)
                {
                    string key = inBounds ? "seedAttemptsCrowded" : "seedAttemptsOutOfBounds";
                    state.Write(key, state.Read<long>(key) + 1);
                }
                remaining = seedIntervalSeconds;
            }
            data.Write("biomass", biomass);
            data.Write("seedInSeconds", Math.Max(-seedIntervalSeconds, remaining));
        }
    }
}
