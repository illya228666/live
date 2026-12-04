using ArtificialLife.Core;

namespace ArtificialLife.Modules.Garden;

/// <summary>Edible, heat-sensitive colonies; every clock, seed and growth value travels with the world.</summary>
public sealed class RuntimeFlora : IRuntimeModule
{
    public const string Plant = "flora.plant";
    private const string InheritedCap = "dispersalMaximumPlants";
    private int maximumPlants;
    private const string WetRootUptake = "wetRootUptake";
    private bool heritableDispersal, useInheritedCap, showWetRootUptake, hasWetRootVisual;
    private double growthPerSecond, maintenancePerSecond, seedIntervalSeconds, moistureStrength;

    public void Register(ModuleBuilder builder)
    {
        heritableDispersal = builder.Settings.Boolean("heritableDispersal");
        maximumPlants = builder.Settings.Integer("maximumPlants", heritableDispersal ? int.MaxValue : 48);
        useInheritedCap = heritableDispersal && builder.Settings.Integer("maximumPlants", 0) == 0;
        growthPerSecond = builder.Settings.Number("growthPerSecond", 0.018);
        maintenancePerSecond = builder.Settings.Number("maintenancePerSecond", 0.006);
        seedIntervalSeconds = builder.Settings.Number("seedIntervalSeconds", 24);
        showWetRootUptake = builder.Settings.Boolean("showWetRootUptake");
        hasWetRootVisual = builder.Manifest.Visuals.Any(v => v.Key == "wet-root-uptake");
        moistureStrength = builder.Settings.Number("moistureUptakeStrength", 0);
        if (!double.IsFinite(moistureStrength) || moistureStrength < 0 || moistureStrength > 0.25)
            throw new InvalidDataException("Moisture uptake strength must be in [0, 0.25].");
        if (maximumPlants < 1 || !double.IsFinite(growthPerSecond) || growthPerSecond <= 0 ||
            !double.IsFinite(maintenancePerSecond) || maintenancePerSecond < 0 ||
            !double.IsFinite(seedIntervalSeconds) || seedIntervalSeconds <= 0)
            throw new InvalidDataException("Invalid flora settings.");
        builder.Components.Add(new(Plant, 1, (_, e) => e.Components.ContainsKey("food.apple"), (_, _, data) =>
        {
            InitializeWetGlow(data);
            data.Write("biomass", 0.2);
            data.Write("seedInSeconds", seedIntervalSeconds);
            if (heritableDispersal) data.Write(FloraDispersal.TraitKey, 0.0);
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
        if (builder.Settings.Boolean("habitatDiagnostics"))
            builder.Metrics.Add(frame => FloraHabitat.Measure(frame, growthPerSecond, maintenancePerSecond, moistureStrength));
    }

    public void Migrate(RuntimeWorld world, ModuleManifest? previous)
    {
        var state = world.State("flora");
        // A missing alpha binding uses the renderer's default of 1, so establish zero
        // before any frame can be published, including the frame immediately after activation.
        foreach (var plant in world.Entities.Where(e => e.Components.ContainsKey(Plant)))
            InitializeWetGlow(plant.Require(Plant));
        if (!heritableDispersal) return;
        if (useInheritedCap && previous is not null)
        {
            int previousCap = new RuntimeSettings(previous.Settings).Integer("maximumPlants", 0);
            if (previousCap > 0) state.Write(InheritedCap, previousCap);
        }
        FloraDispersal.Migrate(world);
    }

    private void InitializeWetGlow(ComponentData data)
    {
        if (showWetRootUptake || hasWetRootVisual) data.Write(WetRootUptake, 0.0);
    }

    private void Update(RuntimeWorld world)
    {
        var plants = world.Entities.Where(e => e.Components.ContainsKey(Plant)).ToArray();
        var emitters = world.Entities.Where(e => e.Components.ContainsKey("temperature.emitter")).ToArray();
        var survivors = new List<(RuntimeEntity Plant, double Biomass)>(plants.Length);
        var growth = new List<(RuntimeEntity Plant, double InitialMass, double Suitability, double NetGrowth, int SoilCell, double Demand, double Moisture)>(plants.Length);
        double dt = world.Options.TimeStep;
        var state = world.State("flora");
        var soil = world.ModuleState.TryGetValue(RuntimeSoil.Id, out var soilState) ? new SoilExchange(soilState, world.Options) : null;
        // Observe the last available weather field. No tied scheduler order or required weather module.
        var moisture = soil is not null && (moistureStrength > 0 || showWetRootUptake) ? FloraMoisture.Create(world.Entities
            .Where(e => e.Components.ContainsKey(FloraMoisture.Ground))
            .Select(e => (e.Position, e.Require(FloraMoisture.Ground).Read<double>("wetness")))) : null;
        // Calculate crowding from the same initial plants for everyone, including neighbors dying this step.
        foreach (var plant in plants)
        {
            var data = plant.Require(Plant);
            double heat = emitters.Sum(e =>
            {
                var emitter = e.Require("temperature.emitter");
                return FloraHabitat.HeatAt(plant.Position, e.Position, emitter.Read<double>("strength"), emitter.Read<double>("radius"));
            });
            int neighbors = plants.Count(e => e.Id != plant.Id && e.Position.DistanceTo(plant.Position) < FloraHabitat.CrowdingRadius);
            double suitability = FloraHabitat.Suitability(heat, neighbors);
            double netGrowth = growthPerSecond * suitability - maintenancePerSecond;
            double initialMass = data.Read<double>("biomass");
            int cell = soil?.CellAt(plant.Position) ?? 0;
            double localMoisture = moisture?.At(plant.Position) ?? 0.5;
            double potential = (soil?.UptakeLimit ?? 0) * FloraMoisture.UptakeFactor(localMoisture, moistureStrength);
            double demand = soil is null ? 0 : Math.Min(potential, Math.Clamp(1 - (initialMass + netGrowth * dt), 0, 1));
            soil?.Claim(cell, demand);
            growth.Add((plant, initialMass, suitability, netGrowth, cell, demand, localMoisture));
        }

        foreach (var (plant, initialMass, suitability, netGrowth, cell, demand, localMoisture) in growth)
        {
            double uptake = soil?.Uptake(cell, demand) ?? 0;
            double biomass = Math.Min(1, initialMass + netGrowth * dt + uptake);
            // At exhaustion only the available tissue was spent. Deletion adds no second deposit.
            soil?.Deposit(cell, Math.Min(maintenancePerSecond * dt, initialMass + growthPerSecond * suitability * dt + uptake));
            if (biomass <= 0)
            {
                world.Entities.Remove(plant);
                state.Write("exhaustionDeaths", state.Read<long>("exhaustionDeaths") + 1);
                continue;
            }
            var data = plant.Require(Plant);
            data.Write("suitability", suitability);
            data.Write("netGrowthPerSecond", netGrowth + uptake / dt);
            if (plant.Components.TryGetValue(RuntimeSoil.Root, out var root))
                root.Write("uptakePerSecond", uptake / dt);
            if (showWetRootUptake || hasWetRootVisual)
                data.Write(WetRootUptake, showWetRootUptake ? uptake / dt * Math.Max(0, 2 * localMoisture - 1) : 0.0);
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
            if (biomass >= FloraHabitat.MatureMass && remaining <= 0 && count < cap)
            {
                double angle = world.Random("flora") * Math.Tau;
                double sample = world.Random("flora");
                var dispersal = heritableDispersal ? FloraDispersal.Read(data) : default;
                double distance = heritableDispersal ? dispersal.Distance(sample) : 6 + sample * 8;
                var position = new Position(plant.Position.X + Math.Cos(angle) * distance, plant.Position.Y + Math.Sin(angle) * distance);
                if (world.Contains(position) && world.Entities.All(e => !e.Components.ContainsKey(Plant) || e.Position.DistanceTo(position) >= FloraHabitat.Spacing))
                {
                    var seed = world.CreateEntity(position);
                    seed.Components["food.apple"] = new();
                    seed.Components["nutrition"] = new(); seed.Require("nutrition").Write("reduction", 0.2);
                    seed.Components["vision.appearance"] = new();
                    seed.Require("vision.appearance").Write("type", "vision.appearance.diamond.v1");
                    seed.Require("vision.appearance").Write("diameter", 2.0);
                    // In this mode the new colony occupies its position before the next seed attempt.
                    if (heritableDispersal)
                    {
                        seed.Components[Plant] = dispersal.CreateOffspring(world, seedIntervalSeconds, distance);
                        InitializeWetGlow(seed.Require(Plant));
                    }
                    count++;
                    state.Write("seedlings", state.Read<long>("seedlings") + 1);
                    biomass -= heritableDispersal ? FloraDispersal.SeedBudget : 0.18;
                }
                remaining = seedIntervalSeconds;
            }
            data.Write("biomass", biomass);
            data.Write("seedInSeconds", Math.Max(-seedIntervalSeconds, remaining));
        }
    }
}
