using ArtificialLife.Core;

namespace ArtificialLife.Modules.Garden;

/// <summary>Edible, heat-sensitive colonies; every clock, seed and growth value travels with the world.</summary>
public sealed class RuntimeFlora : IRuntimeModule
{
    public const string Plant = "flora.plant";
    private const string InheritedCap = "dispersalMaximumPlants";
    private int maximumPlants, initialPlantCount;
    private bool heritableDispersal, useInheritedCap, resourceGrowth;
    private double seedMaturityMass, seedMassScale, productiveLifetime;
    private double growthPerSecond, maintenancePerSecond, seedIntervalSeconds, crowdingRadius, seedSpacing, competitionRampSeconds;
    private double rootRadius, canopyShadeStrength, canopyRampSeconds, initialPlantMass;

    public void Register(ModuleBuilder builder)
    {
        builder.PhysicalParts.Add(new("stem", "Стебель", "stem", "#7d9d64", Fibres: .15));
        builder.PhysicalParts.Add(new("root", "Корень", "root", "#a08056", Absorption: 1 / .3));
        builder.PhysicalParts.Add(new("leaf", "Лист", "leaf", "#a2ca79", Surface: 1 / .4));
        builder.Organisms.Add(new("Растение", (world, position) =>
        {
            var plant = CreatePlantEntity(world, position);
            InitializePlant(plant.Components[Plant] = new(), .2, seedIntervalSeconds);
            GardenEvolution.Plant(world, plant);
            return plant;
        }, (world, plant, amount) =>
        {
            var data = plant.Require(Plant);
            data.Write("biomass", data.Read<double>("biomass") + amount);
            var state = world.State("flora");
            state.Write("interventionMass", state.Read<double>("interventionMass") + amount);
        }, plant => plant.Require(Plant).Read<double>("biomass")));
        heritableDispersal = builder.Settings.Boolean("heritableDispersal");
        maximumPlants = builder.Settings.Integer("maximumPlants", heritableDispersal ? int.MaxValue : 48);
        useInheritedCap = heritableDispersal && builder.Settings.Integer("maximumPlants", 0) == 0;
        initialPlantCount = builder.Settings.Integer("initialPlantCount", 0);
        initialPlantMass = builder.Settings.Number("initialPlantMass", .8);
        rootRadius = builder.Settings.Number("rootRadius", 0);
        seedMaturityMass = builder.Settings.Number("seedMaturityMass", FloraHabitat.MatureMass);
        seedMassScale = builder.Settings.Number("seedMassScale", 1);
        productiveLifetime = builder.Settings.Number("productiveLifetimeSeconds", 0);
        if (!double.IsFinite(seedMaturityMass + seedMassScale + productiveLifetime) || productiveLifetime < 0 ||
            seedMassScale is <= 0 or > 1 || seedMaturityMass <= FloraDispersal.SeedBudget * seedMassScale ||
            (!heritableDispersal && seedMassScale != 1))
            throw new InvalidDataException("A seed donor must retain living tissue.");
        growthPerSecond = builder.Settings.Number("growthPerSecond", 0.018);
        maintenancePerSecond = builder.Settings.Number("maintenancePerSecond", 0.006);
        seedIntervalSeconds = builder.Settings.Number("seedIntervalSeconds", 24);
        crowdingRadius = builder.Settings.Number("crowdingRadius", FloraHabitat.CrowdingRadius);
        seedSpacing = builder.Settings.Number("seedSpacing", FloraHabitat.Spacing);
        competitionRampSeconds = builder.Settings.Number("competitionRampSeconds", 0);
        canopyShadeStrength = builder.Settings.Number("canopyShadeStrength", 0);
        canopyRampSeconds = builder.Settings.Number("canopyRampSeconds", 0);
        resourceGrowth = builder.Settings.Boolean("resourceGrowth");
        if (!double.IsFinite(competitionRampSeconds) || competitionRampSeconds < 0 ||
            !double.IsFinite(canopyShadeStrength) || canopyShadeStrength is < 0 or > 8 ||
            !double.IsFinite(canopyRampSeconds) || canopyRampSeconds < 0 ||
            !double.IsFinite(crowdingRadius) || crowdingRadius <= 0 ||
            !double.IsFinite(seedSpacing) || seedSpacing <= 0)
            throw new InvalidDataException("Invalid flora spacing settings.");
        if (maximumPlants < 1 || initialPlantCount < 0 || initialPlantCount > maximumPlants ||
            !double.IsFinite(initialPlantMass) || initialPlantMass is <= 0 or > 1 ||
            !double.IsFinite(rootRadius) || rootRadius < 0 ||
            !double.IsFinite(growthPerSecond) || growthPerSecond <= 0 ||
            !double.IsFinite(maintenancePerSecond) || maintenancePerSecond < 0 ||
            !double.IsFinite(seedIntervalSeconds) || seedIntervalSeconds <= 0)
            throw new InvalidDataException("Invalid flora settings.");
        builder.Components.Add(new(Plant, 1, (_, e) => e.Components.ContainsKey("food.apple"), (_, _, data) =>
        {
            InitializePlant(data, 0.2, seedIntervalSeconds);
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
            builder.Metrics.Add(frame =>
            {
                var state = frame.ModuleState["flora"];
                // This old upper-bound diagnostic assumes independent additive soil uptake.
                if (state.Read<bool>("resourceGrowthEnabled")) return [];
                int cap = useInheritedCap ? state.Read(InheritedCap, maximumPlants) : maximumPlants;
                return FloraHabitat.Measure(frame, growthPerSecond, maintenancePerSecond, seedSpacing,
                    state.Read("activeCrowdingRadius", crowdingRadius), heritableDispersal, cap,
                    canopyShadeStrength, CanopyBlend(frame.Time, state.Read("canopyStartedAt", double.NegativeInfinity)),
                    seedMaturityMass);
            });
        if (resourceGrowth) builder.Metrics.Add(MeasureResources);
        if (canopyShadeStrength > 0) builder.Metrics.Add(frame =>
        {
            var shares = frame.Entities.Where(e => e.Components.ContainsKey(Plant))
                .Select(e => e.Components[Plant].Read("lightShare", double.NaN)).Where(double.IsFinite).ToArray();
            return [KeyValuePair.Create("canopySampledPlants", (double)shares.Length),
                KeyValuePair.Create("meanLightShare", shares.Length == 0 ? 0 : shares.Average()),
                KeyValuePair.Create("canopyShadedPlants", (double)shares.Count(x => x < 0.75))];
        });
        if (competitionRampSeconds > 0) builder.Metrics.Add(frame => [
            KeyValuePair.Create("activeCrowdingRadius", frame.ModuleState["flora"].Read("activeCrowdingRadius", crowdingRadius))
        ]);
    }

    public void Migrate(RuntimeWorld world, ModuleManifest? previous)
    {
        var state = world.State("flora");
        if (!resourceGrowth && state.Read<bool>("resourceGrowthEnabled"))
            RetireResourceStores(world, state);
        if (canopyShadeStrength > 0)
        {
            if (previous is not null && !state.Read<bool>("canopyEnabled")) state.Write("canopyStartedAt", world.Time);
            state.Write("canopyEnabled", true);
        }
        else
        {
            state.Values.Remove("canopyEnabled");
            state.Values.Remove("canopyStartedAt");
        }
        if (previous is not null && competitionRampSeconds > 0)
        {
            var prior = new RuntimeSettings(previous.Settings);
            double oldTarget = prior.Number("crowdingRadius", FloraHabitat.CrowdingRadius);
            double oldDuration = prior.Number("competitionRampSeconds", 0);
            if (oldTarget != crowdingRadius || oldDuration != competitionRampSeconds)
            {
                // Begin at the actual current radius, including an upgrade mid-transition.
                // A code/diagnostic upgrade with unchanged rules must not restart that transition.
                double from = state.Read("activeCrowdingRadius", oldTarget);
                state.Write("crowdingRampStartAge", world.Age);
                state.Write("crowdingRampFrom", from);
                state.Write("activeCrowdingRadius", from);
            }
        }
        else
        {
            state.Values.Remove("crowdingRampStartAge");
            state.Values.Remove("crowdingRampFrom");
            state.Values.Remove("activeCrowdingRadius");
        }
        if (initialPlantCount > 0 && previous is null && world.Age == 0 && !world.HasAgent &&
            !world.Entities.Any(entity => entity.Components.ContainsKey("food.apple")))
            SowFounders(world);
        if (!heritableDispersal) return;
        if (useInheritedCap && previous is not null)
        {
            int previousCap = new RuntimeSettings(previous.Settings).Integer("maximumPlants", 0);
            if (previousCap > 0) state.Write(InheritedCap, previousCap);
        }
        FloraDispersal.Migrate(world);
    }

    private static void RetireResourceStores(RuntimeWorld world, ComponentData state)
    {
        var water = new RootWaterExchange(world);
        if (!water.Available || !world.ModuleState.TryGetValue(RuntimeSoil.Id, out var soilState))
            throw new InvalidDataException("Cannot retire plant reserves without their original reservoirs.");
        var soil = new SoilExchange(soilState, world.Options);
        double returned = 0;
        foreach (var plant in world.Entities.Where(e => e.Components.ContainsKey(Plant)))
        {
            var data = plant.Require(Plant);
            water.ReturnVapor(data.Read<double>(PlantResourceBudget.WaterKey));
            double minerals = data.Read<double>(PlantResourceBudget.MineralKey);
            soil.Deposit(soil.CellAt(plant.Position), minerals);
            returned += minerals;
            data.Values.Remove(PlantResourceBudget.WaterKey);
            data.Values.Remove(PlantResourceBudget.MineralKey);
            data.Values.Remove("growthLimit");
            data.Values.Remove("waterStress");
        }
        water.Commit(); soil.Commit();
        state.Write("mineralsReturned", state.Read<double>("mineralsReturned") + returned);
        state.Values.Remove("resourceGrowthEnabled");
    }

    private void Update(RuntimeWorld world)
    {
        var plants = world.Entities.Where(e => e.Components.ContainsKey(Plant)).ToArray();
        var emitters = world.Entities.Where(e => e.Components.ContainsKey("temperature.emitter")).ToArray();
        var survivors = new List<(RuntimeEntity Plant, double Biomass)>(plants.Length);
        var growth = new List<(RuntimeEntity Plant, double InitialMass, double Suitability, double Light, double NetGrowth,
            int SoilCell, double Demand, List<SoilClaim>? RootClaims, PlantResourceBudget Budget, double WaterAvailable)>(plants.Length);
        double dt = world.Options.TimeStep;
        var state = world.State("flora");
        var soil = world.ModuleState.TryGetValue(RuntimeSoil.Id, out var soilState) ? new SoilExchange(soilState, world.Options) : null;
        var water = resourceGrowth && !world.HasAgent && soil is not null ? new RootWaterExchange(world) : null;
        bool integrated = water?.Available == true;
        if (integrated) state.Write("resourceGrowthEnabled", true);
        else state.Values.Remove("resourceGrowthEnabled");
        double ambient = world.ModuleState.TryGetValue("temperature", out var climate) ? climate.Read("ambient", 18.0) : 18;
        double activeCrowdingRadius = crowdingRadius;
        if (competitionRampSeconds > 0 && state.Values.ContainsKey("crowdingRampStartAge"))
        {
            double elapsed = (world.Age - state.Read<long>("crowdingRampStartAge")) * dt;
            double blend = Math.Clamp(elapsed / competitionRampSeconds, 0, 1);
            double from = state.Read<double>("crowdingRampFrom");
            activeCrowdingRadius = from + (crowdingRadius - from) * blend;
            if (state.Read("activeCrowdingRadius", crowdingRadius) != activeCrowdingRadius)
                state.Write("activeCrowdingRadius", activeCrowdingRadius);
        }
        var neighborhood = new FloraNeighborhood(activeCrowdingRadius);
        // Stable summation order, even after component dictionaries are restored from a checkpoint.
        foreach (var plant in plants.OrderBy(p => p.Id))
            neighborhood.Add(plant.Id, plant.Position, plant.Require(Plant).Read<double>("biomass"));
        double canopyBlend = CanopyBlend(world.Time, state.Read("canopyStartedAt", double.NegativeInfinity));
        // Calculate crowding from the same initial plants for everyone, including neighbors dying this step.
        foreach (var plant in plants)
        {
            var data = plant.Require(Plant);
            var genome = GardenEvolution.Plant(world, plant);
            double heat = emitters.Sum(e =>
            {
                var emitter = e.Require("temperature.emitter");
                double strength = emitter.Read<double>("strength");
                double period = emitter.Read<double>("period");
                if (integrated && period > 0) strength *= 1 + emitter.Read<double>("amplitude") * Math.Sin(Math.Tau * world.Time / period);
                return FloraHabitat.HeatAt(plant.Position, e.Position, strength, emitter.Read<double>("radius"));
            });
            var (neighbors, shade) = neighborhood.Competition(plant.Position, plant.Id, activeCrowdingRadius);
            double light = FloraHabitat.LightShare(neighbors, shade, canopyShadeStrength, canopyBlend);
            light *= EvolutionData.PhysicalEffect(plant, world, p => p.Surface);
            double suitability = canopyBlend == 0 ? FloraHabitat.Suitability(heat, neighbors) : FloraHabitat.ThermalShare(heat) * light;
            if (canopyBlend == 0) suitability *= EvolutionData.PhysicalEffect(plant, world, p => p.Surface);
            double netGrowth = growthPerSecond * suitability - maintenancePerSecond;
            double initialMass = data.Read<double>("biomass");
            int cell = soil?.CellAt(plant.Position) ?? 0;
            double maximumMass = genome?.TargetMass ?? 1;
            double productiveLight = light;
            if (integrated && productiveLifetime > 0)
            {
                // Older leaves cease photosynthesis. Roots, respiration and litter return
                // still use the same budgets until the last tissue has been exhausted.
                if (!data.Values.ContainsKey("senescenceAt"))
                {
                    double lifespan = productiveLifetime * (.65 + .7 * world.Random("flora"));
                    data.Write("senescenceAt", world.Time + lifespan);
                }
                if (world.Time >= data.Read<double>("senescenceAt")) productiveLight = 0;
            }
            var budget = integrated ? PlantResourceBudget.Create(initialMass, dt, growthPerSecond, maintenancePerSecond, productiveLight, ambient + heat, maximumMass) : default;
            double demand = soil is null || integrated ? 0 : Math.Min(soil.UptakeLimit, Math.Clamp(maximumMass - (initialMass + netGrowth * dt), 0, maximumMass));
            if (integrated) water!.Claim(plant, rootRadius, budget.WaterDemand(data.Read<double>(PlantResourceBudget.WaterKey), dt) *
                EvolutionData.PhysicalEffect(plant, world, p => p.Absorption));
            var rootClaims = rootRadius > 0 ? soil?.ClaimRoots(plant.Position, cell, rootRadius, demand) : null;
            if (rootRadius == 0) soil?.Claim(cell, demand);
            growth.Add((plant, initialMass, suitability, light, netGrowth, cell, demand, rootClaims, budget, 0));
        }

        if (integrated)
            for (int i = 0; i < growth.Count; i++)
            {
                var entry = growth[i];
                var data = entry.Plant.Require(Plant);
                entry.WaterAvailable = data.Read<double>(PlantResourceBudget.WaterKey) + water!.Uptake(entry.Plant);
                entry.Demand = entry.Budget.MineralDemand(data.Read<double>(PlantResourceBudget.MineralKey), soil!.ResourceUptakeLimit, dt, entry.WaterAvailable) *
                    EvolutionData.PhysicalEffect(entry.Plant, world, p => p.Absorption);
                if (rootRadius > 0) entry.RootClaims = soil.ClaimRoots(entry.Plant.Position, entry.SoilCell, rootRadius, entry.Demand);
                else soil.Claim(entry.SoilCell, entry.Demand);
                growth[i] = entry;
            }

        double drawnMinerals = 0, convertedMinerals = 0, returnedMinerals = 0;
        foreach (var (plant, initialMass, suitability, light, netGrowth, cell, demand, rootClaims, budget, waterAvailable) in growth)
        {
            double uptake = rootRadius > 0 ? soil?.Uptake(rootClaims) ?? 0 : soil?.Uptake(cell, demand) ?? 0;
            var data = plant.Require(Plant);
            double biomass, realizedRate;
            if (integrated)
            {
                var result = budget.Settle(waterAvailable,
                    data.Read<double>(PlantResourceBudget.MineralKey) + uptake);
                biomass = result.Mass;
                bool dies = biomass <= 0;
                double returned = result.ExcessMinerals + (dies ? result.Minerals : 0);
                soil!.Deposit(cell, result.Shed + returned);
                water!.ReturnVapor(result.ToVapor + (dies ? result.Water : 0));
                drawnMinerals += uptake;
                convertedMinerals += result.Growth;
                returnedMinerals += returned;
                data.Write(PlantResourceBudget.WaterKey, result.Water);
                data.Write(PlantResourceBudget.MineralKey, result.Minerals);
                data.Write("waterStress", result.WaterStress);
                data.Write("growthLimit", result.Limit);
                realizedRate = (biomass - initialMass) / dt;
            }
            else
            {
                double maximumMass = EvolutionData.Read(plant)?.TargetMass ?? 1;
                biomass = Math.Min(Math.Max(initialMass, maximumMass), initialMass + netGrowth * dt + uptake);
                // At exhaustion only the available tissue was spent. Deletion adds no second deposit.
                soil?.Deposit(cell, Math.Min(maintenancePerSecond * dt, initialMass + growthPerSecond * suitability * dt + uptake));
                realizedRate = netGrowth + uptake / dt;
            }
            if (world.Service<IEvolution>() is { } evolution)
            {
                var development = evolution.Develop(world, plant, Math.Max(0, biomass), Math.Max(0, realizedRate * dt));
                double returned = development.MaterialLost + development.EnergySpent;
                biomass = Math.Max(0, development.BodyMass - development.EnergySpent);
                soil?.Deposit(cell, returned);
            }
            if (biomass <= 0)
            {
                world.Entities.Remove(plant);
                state.Write("exhaustionDeaths", state.Read<long>("exhaustionDeaths") + 1);
                continue;
            }
            data.Write("suitability", suitability);
            if (canopyShadeStrength > 0) data.Write("lightShare", light);
            else data.Values.Remove("lightShare");
            data.Write("netGrowthPerSecond", realizedRate);
            if (plant.Components.TryGetValue(RuntimeSoil.Root, out var root))
                root.Write("uptakePerSecond", uptake / dt);
            survivors.Add((plant, biomass));
        }
        water?.Commit();

        // All exhausted plants free their space and capacity before any seed is attempted.
        int count = survivors.Count;
        int cap = useInheritedCap ? state.Read<int>(InheritedCap, maximumPlants) : maximumPlants;
        double seedCost = heritableDispersal ? FloraDispersal.SeedBudget * seedMassScale : .18;
        var seedSites = new FloraNeighborhood(seedSpacing);
        foreach (var (plant, biomass) in survivors) seedSites.Add(plant.Id, plant.Position, biomass);
        foreach (var (plant, grownBiomass) in survivors)
        {
            var data = plant.Require(Plant);
            var parentGenome = GardenEvolution.Plant(world, plant);
            double biomass = grownBiomass;
            double remaining = data.Read<double>("seedInSeconds") - dt;
            if (biomass >= seedMaturityMass && remaining <= 0 && count < cap)
            {
                double angle = world.Random("flora") * Math.Tau;
                double sample = world.Random("flora");
                var dispersal = heritableDispersal ? FloraDispersal.Read(data) : default;
                double distance = heritableDispersal ? dispersal.Distance(sample) : 6 + sample * 8;
                var position = new Position(plant.Position.X + Math.Cos(angle) * distance, plant.Position.Y + Math.Sin(angle) * distance);
                if (world.Contains(position) && !seedSites.Occupied(position, seedSpacing))
                {
                    var seed = CreatePlantEntity(world, position);
                    double additional = 0;
                    // In this mode the new colony occupies its position before the next seed attempt.
                    if (heritableDispersal)
                    {
                        var evolution = world.Service<IEvolution>();
                        var inherited = evolution is not null && parentGenome is not null ?
                            evolution.Inherit(world, parentGenome, null, plant.Position) : null;
                        seed.Components[Plant] = dispersal.CreateOffspring(world, seedIntervalSeconds, distance,
                            inherited?.Genome.Value("dispersal"), seedMassScale);
                        if (inherited is not null)
                        {
                            additional = GardenEvolution.AdditionalContribution(parentGenome!, biomass - seedCost,
                                GardenEvolution.AdditionalDemand(inherited.Genome, parentGenome!, dispersal.SeedReserve * seedMassScale));
                            seed.Require(Plant).Write("biomass", dispersal.SeedReserve * seedMassScale + additional);
                            evolution!.Birth(world, seed, inherited);
                        }
                        seedSites.Add(seed.Id, position, 0);
                    }
                    if (integrated)
                    {
                        if (!heritableDispersal)
                        {
                            var seedData = seed.Components[Plant] = new();
                            InitializePlant(seedData, .18, seedIntervalSeconds);
                            seedSites.Add(seed.Id, position, 0);
                        }
                        var child = seed.Require(Plant);
                        double seedMass = child.Read<double>("biomass");
                        double share = seedMass / biomass;
                        foreach (var key in new[] { PlantResourceBudget.WaterKey, PlantResourceBudget.MineralKey })
                        {
                            double reserve = data.Read<double>(key);
                            double transfer = reserve * share;
                            child.Write(key, transfer);
                            data.Write(key, reserve - transfer);
                        }
                        // Biomass paid by the parent traces either to the seed or to local organic residue.
                        if (heritableDispersal) soil!.Deposit(soil.CellAt(plant.Position), seedCost + additional - seedMass);
                    }
                    count++;
                    state.Write("seedlings", state.Read<long>("seedlings") + 1);
                    biomass -= seedCost + additional;
                }
                remaining = seedIntervalSeconds;
            }
            data.Write("biomass", biomass);
            data.Write("seedInSeconds", Math.Max(-seedIntervalSeconds, remaining));
        }
        soil?.Commit();
        if (integrated)
        {
            state.Write("mineralsDrawn", state.Read<double>("mineralsDrawn") + drawnMinerals);
            state.Write("mineralsConverted", state.Read<double>("mineralsConverted") + convertedMinerals);
            state.Write("mineralsReturned", state.Read<double>("mineralsReturned") + returnedMinerals);
        }
    }

    private static IEnumerable<KeyValuePair<string, double>> MeasureResources(RuntimeFrame frame)
    {
        var state = frame.ModuleState["flora"];
        if (!state.Read<bool>("resourceGrowthEnabled")) return [];
        var plants = frame.Entities.Where(e => e.Components.ContainsKey(Plant)).Select(e => e.Components[Plant]).ToArray();
        double reserve = plants.Sum(d => d.Read<double>(PlantResourceBudget.MineralKey));
        double drawn = state.Read<double>("mineralsDrawn"), converted = state.Read<double>("mineralsConverted"), returned = state.Read<double>("mineralsReturned");
        return [KeyValuePair.Create("mineralReserve", reserve), KeyValuePair.Create("mineralsConverted", converted),
            KeyValuePair.Create("plantMineralBalanceError", drawn - converted - returned - reserve),
            .. new[] { "water", "minerals", "light", "temperature", "capacity" }.Select(limit =>
                KeyValuePair.Create("growthLimited:" + limit, (double)plants.Count(d => d.Read<string>("growthLimit") == limit)))];
    }

    private double CanopyBlend(double time, double start) => canopyShadeStrength <= 0 ? 0 :
        canopyRampSeconds <= 0 ? 1 : Math.Clamp((time - start) / canopyRampSeconds, 0, 1);

    private void SowFounders(RuntimeWorld world)
    {
        const string stream = "flora.founders";
        world.State("rng:" + stream).Write("state", world.State("rng:flora").Read<ulong>("state") ^ 0x9DE6B871BDC0CB9BUL);
        int columns = (int)Math.Clamp(Math.Ceiling(Math.Sqrt(initialPlantCount * (world.Options.Width / world.Options.Height))),
            1, initialPlantCount);
        int rows = (int)Math.Ceiling((double)initialPlantCount / columns);
        double cellWidth = world.Options.Width / columns;
        double cellHeight = world.Options.Height / rows;
        for (int i = 0; i < initialPlantCount; i++)
        {
            double x = (i % columns + 0.3 + world.Random(stream) * 0.4) * cellWidth;
            double y = (i / columns + 0.3 + world.Random(stream) * 0.4) * cellHeight;
            var founder = CreatePlantEntity(world, new Position(x, y));
            var data = founder.Components[Plant] = new();
            InitializePlant(data, initialPlantMass, seedIntervalSeconds * (1 + world.Random(stream)));
        }
    }

    private void InitializePlant(ComponentData data, double biomass, double seedDelay)
    {
        data.Write("biomass", biomass);
        data.Write("seedInSeconds", seedDelay);
        if (heritableDispersal) data.Write(FloraDispersal.TraitKey, 0.0);
    }

    private static RuntimeEntity CreatePlantEntity(RuntimeWorld world, Position position)
    {
        var entity = world.CreateEntity(position);
        entity.Components["food.apple"] = new();
        entity.Components["nutrition"] = new();
        entity.Require("nutrition").Write("reduction", 0.2);
        entity.Components["vision.appearance"] = new();
        var appearance = entity.Require("vision.appearance");
        appearance.Write("type", "vision.appearance.diamond.v1");
        appearance.Write("diameter", 2.0);
        return entity;
    }
}
