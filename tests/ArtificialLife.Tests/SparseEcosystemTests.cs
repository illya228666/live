using System.Reflection;
using System.Text.Json;
using ArtificialLife.Application;
using ArtificialLife.Core;
using ArtificialLife.Modules.WaterCycle;
using Xunit;

namespace ArtificialLife.Tests;

public sealed class SparseEcosystemTests
{
    [Fact]
    public void SmallSeedsAndSenescingPlantsKeepMineralsAndWaterInCirculation()
    {
        var world = new RuntimeWorld { Agent = null! };
        using var weather = new RuntimeWaterCycle();
        weather.Migrate(world, null);
        var soil = world.State("soil");
        soil.Write("mineral", new double[256]);
        soil.Write("organic", new double[256]);
        soil.Write("uptakePerSecond", .016);
        var parent = Plant(world, new(50, 50), .25, 0);
        var grow = Grow(new { resourceGrowth = true, heritableDispersal = true, seedMassScale = .5,
            seedMaturityMass = .205, productiveLifetimeSeconds = 12000 });
        grow(world);
        Assert.Equal(.1, world.State("flora").Read<double>("dispersalReserve"), 11);
        Assert.InRange(parent.Require("flora.plant").Read<double>("senescenceAt"), 7800, 16200);
        var plants = world.Entities.Where(e => e.Components.ContainsKey("flora.plant")).ToArray();
        Assert.Equal(2, plants.Length);
        Assert.Equal(.25, plants.Sum(Mass) + soil.Read<double[]>("organic").Sum(), 11);
        foreach (var plant in plants) plant.Require("flora.plant").Write("senescenceAt", 0.0);
        soil.Write("mineral", Enumerable.Repeat(1.0, 256).ToArray());
        for (int step = 0; step < 200; step++) grow(world);
        Assert.DoesNotContain(world.Entities, e => e.Components.ContainsKey("flora.plant"));
        Assert.Equal(256.25, soil.Read<double[]>("organic").Sum() + soil.Read<double[]>("mineral").Sum(), 10);
        var water = world.State("water-cycle");
        Assert.Equal(water.Read<double>("totalWater"), water.Read<double>("vapor") + world.Entities
            .Sum(e => e.Components.TryGetValue("water-cycle.ground", out var d) ? d.Read<double>("wetness") : 0), 11);
    }

    [Fact]
    public void FreshWorldSowsOneFounderPerZoneAndRestoresWithoutResowing()
    {
        using var packages = new GardenTests.GardenPackages(floraSettings: new
        {
            initialPlantCount = 36, heritableDispersal = true, rootRadius = 8.0
        });
        var options = packages.Options with
        {
            WorldSeed = 42,
            Packages = [.. packages.Options.Packages, new("flora", GardenTests.FloraVersion), new("soil", "1.0.0")]
        };
        using var first = new RuntimeSession(options);
        using var second = new RuntimeSession(options);
        using var otherSeed = new RuntimeSession(options with { WorldSeed = 43 });
        static EntitySnapshot[] Plants(RuntimeSession world) =>
            world.Snapshot().Entities.Where(e => e.Components.ContainsKey("flora.plant")).ToArray();

        var founders = Plants(first);
        Assert.Equal(0, first.Age);
        Assert.Equal(36, founders.Length);
        Assert.Equal(36, founders.Select(e => (
            (int)(e.Position.X * 6 / options.World.Width),
            (int)(e.Position.Y * 6 / options.World.Height))).Distinct().Count());
        Assert.All(founders, e => Assert.Equal(0.8, e.Components["flora.plant"].Read<double>("biomass")));
        Assert.Equal(founders.Select(e => e.Position), Plants(second).Select(e => e.Position));
        Assert.False(founders.Select(e => e.Position).SequenceEqual(Plants(otherSeed).Select(e => e.Position)));
        GardenTests.AssertExactContinuation(first);

        using var older = new RuntimeSession(packages.Options);
        older.AdvanceWorld();
        var outcome = older.Activate(new("late-flora", [new("flora", GardenTests.FloraVersion)]));
        Assert.True(outcome.Accepted, outcome.Message);
        Assert.Empty(Plants(older));
    }

    [Theory]
    [InlineData(0.002, 0.001)]
    [InlineData(0.02, 0.003)]
    public void ExpandedRootsShareNearbyCellsAndRespectThePerPlantLimit(double available, double expectedUptake)
    {
        var world = new RuntimeWorld { Agent = null! };
        var first = Plant(world, new(3.125, 3.125), 0.5);
        var second = Plant(world, new(9.375, 9.375), 0.5);
        var minerals = new double[16 * 16];
        minerals[1] = available / 2;
        minerals[16] = available / 2;
        minerals[^1] = 1.0;
        var soil = world.State("soil");
        soil.Write("uptakePerSecond", 0.003);
        soil.Write("organic", new double[minerals.Length]);
        soil.Write("mineral", minerals);
        var control = world.Copy();

        Grow(new { })(control);
        Grow(new { rootRadius = 8.0 })(world);

        foreach (var plant in new[] { first, second })
            Assert.Equal(expectedUptake, Mass(plant) - Mass(control.Entities.Single(e => e.Id == plant.Id)), 12);
        Assert.Equal(expectedUptake * 2, soil.Read<double>("rootUptake"), 12);
        Assert.Equal(available / 2 - expectedUptake, soil.Read<double[]>("mineral")[1], 12);
        Assert.Equal(available / 2 - expectedUptake, soil.Read<double[]>("mineral")[16], 12);
        Assert.Equal(1.0, soil.Read<double[]>("mineral")[^1]);
        Assert.Equal(0.0, control.State("soil").Read<double>("rootUptake"));
    }

    [Fact]
    public void LowerMaintenanceKeepsAHeatStressedPlantAliveLonger()
    {
        var world = new RuntimeWorld { Agent = null! };
        var plant = Plant(world, new(50, 50), 0.004);
        var heat = world.CreateEntity(plant.Position).Components["temperature.emitter"] = new();
        heat.Write("strength", 40.0);
        heat.Write("radius", 10.0);
        var control = world.Copy();

        Grow(new { })(control);
        Grow(new { maintenancePerSecond = 0.0045 })(world);

        Assert.DoesNotContain(control.Entities, e => e.Id == plant.Id);
        Assert.Contains(plant, world.Entities);
        Assert.Equal(0.0004, Mass(plant), 12);
    }

    [Fact]
    public void LargerCompetitionRadiusOnlyChangesPlantsWithLocalNeighbors()
    {
        var world = new RuntimeWorld { Agent = null! };
        var first = Plant(world, new(30, 30), .45);
        var second = Plant(world, new(38, 30), .45);
        var isolated = Plant(world, new(80, 80), .45);
        var baseline = world.Copy();
        Grow(new { })(baseline);
        Grow(new { crowdingRadius = 8.5 })(world);

        Assert.Equal(3, world.Entities.Count);
        Assert.True(Mass(first) < Mass(baseline.Entities.Single(e => e.Id == first.Id)));
        Assert.True(Mass(second) < Mass(baseline.Entities.Single(e => e.Id == second.Id)));
        Assert.Equal(Mass(isolated), Mass(baseline.Entities.Single(e => e.Id == isolated.Id)));
    }

    [Fact]
    public void WiderSeedSpacingBlocksOnlyTheUnsuitableLocalLanding()
    {
        var world = new RuntimeWorld { Agent = null! };
        var parent = Plant(world, new(50, 50), 1.0, 0.0);
        var witness = world.Copy();
        double angle = witness.Random("flora") * Math.Tau;
        double distance = 6 + witness.Random("flora") * 8;
        var seedSite = new Position(parent.Position.X + Math.Cos(angle) * distance, parent.Position.Y + Math.Sin(angle) * distance);
        Plant(world, new(seedSite.X - Math.Sin(angle) * 5.5, seedSite.Y + Math.Cos(angle) * 5.5), 0.5);
        var baseline = world.Copy();
        Grow(new { })(baseline);
        Grow(new { seedSpacing = 6.2 })(world);
        Assert.Contains(baseline.Entities, e => e.Position == seedSite && e.Components.ContainsKey("food.apple"));
        Assert.DoesNotContain(world.Entities, e => e.Position == seedSite);
        Assert.Equal(2, world.Entities.Count);
    }

    [Fact]
    public void UpgradeWidensCompetitionGraduallyWithoutRemovingExistingEntities()
    {
        const double dt = 0.1;
        using var packages = new GardenTests.GardenPackages(floraSettings: new
        {
            maximumPlants = 3, crowdingRadius = 8.0, competitionRampSeconds = 4 * dt
        });
        using var session = new RuntimeSession(packages.Options with { World = packages.Options.World with { TimeStep = dt } });
        var legacy = session.Activate(new("legacy", [new("flora", "1.0.0")]));
        Assert.True(legacy.Accepted, legacy.Message);
        var prior = session.Snapshot();
        var result = session.Activate(new("competition", [new("flora", GardenTests.FloraVersion)]));
        Assert.True(result.Accepted, result.Message);
        Assert.Equal(prior.Age, session.Age);
        Assert.Equal(prior.Entities.Select(x => x.Id), session.Snapshot().Entities.Select(x => x.Id));
        Assert.Equal(7, session.CaptureMetrics()["flora:activeCrowdingRadius"]);
        for (int i = 0; i < 2; i++) session.AdvanceWorld();
        Assert.InRange(session.CaptureMetrics()["flora:activeCrowdingRadius"], 7.24, 7.51);
        for (int i = 0; i < 4; i++) session.AdvanceWorld();
        Assert.Equal(8, session.CaptureMetrics()["flora:activeCrowdingRadius"]);
    }

    private static double Mass(RuntimeEntity plant) => plant.Require("flora.plant").Read<double>("biomass");

    [Fact]
    public void SeedlingNeedsLessMaintenanceThanAnAdultButCannotSurvivePermanentDrought()
    {
        var world = new RuntimeWorld { Agent = null! };
        using var weather = new RuntimeWaterCycle();
        weather.Migrate(world, null);
        var water = world.State("water-cycle");
        foreach (var ground in world.Entities.Where(e => e.Components.ContainsKey("water-cycle.ground")))
            ground.Require("water-cycle.ground").Write("wetness", 0.0);
        water.Write("vapor", water.Read<double>("totalWater"));
        var seedling = Plant(world, new(8, 8), .15);
        var adult = Plant(world, new(90, 90), .9);
        var soil = world.State("soil");
        soil.Write("mineral", Enumerable.Repeat(1.0, 256).ToArray());
        soil.Write("organic", new double[256]);
        soil.Write("uptakePerSecond", .016);
        var update = Grow(new { resourceGrowth = true, canopyShadeStrength = .9 });

        update(world);
        Assert.InRange(Mass(seedling), .146, .149);
        Assert.True(.9 - Mass(adult) > 2 * (.15 - Mass(seedling)));
        for (int i = 0; i < 300; i++) update(world);
        Assert.DoesNotContain(seedling, world.Entities);
        Assert.Equal(0, water.Read<double>("transpired"));
    }

    [Theory]
    [InlineData("water")]
    [InlineData("minerals")]
    [InlineData("temperature")]
    public void GrowthUsesTheLocallyLimitingResourceInsteadOfAddingMineralMassDirectly(string limit)
    {
        var world = new RuntimeWorld { Agent = null! };
        using var weather = new RuntimeWaterCycle();
        weather.Migrate(world, null);
        var first = Plant(world, new(8, 8), .4);
        var second = Plant(world, new(91, 91), .4);
        var soil = world.State("soil");
        var minerals = Enumerable.Repeat(1.0, 256).ToArray();
        if (limit == "minerals") minerals[(int)(first.Position.Y / world.Options.Height * 16) * 16 +
            (int)(first.Position.X / world.Options.Width * 16)] = 0;
        soil.Write("mineral", minerals);
        soil.Write("organic", new double[256]);
        soil.Write("uptakePerSecond", .016);
        var water = world.State("water-cycle");
        if (limit == "water")
        {
            world.Entities.First(e => e.Components.ContainsKey("water-cycle.ground")).Require("water-cycle.ground").Write("wetness", 0.0);
            water.Write("vapor", water.Read<double>("vapor") + .3);
        }
        if (limit == "temperature")
        {
            var heat = world.CreateEntity(first.Position).Components["temperature.emitter"] = new();
            heat.Write("strength", 60.0); heat.Write("radius", 3.0);
        }
        var update = Grow(new { resourceGrowth = true, canopyShadeStrength = .9 });
        for (int i = 0; i < 10; i++) update(world);
        Assert.True(Mass(first) < .4);
        Assert.True(Mass(second) > .4);
        Assert.Equal(limit, first.Require("flora.plant").Read<string>("growthLimit"));
        double waterInSoil = world.Entities.Where(e => e.Components.ContainsKey("water-cycle.ground"))
            .Sum(e => e.Require("water-cycle.ground").Read<double>("wetness"));
        double waterInPlants = new[] { first, second }.Sum(e => e.Require("flora.plant").Read<double>("waterReserve"));
        Assert.Equal(water.Read<double>("totalWater"), waterInSoil + water.Read<double>("vapor") + waterInPlants, 11);
        var flora = world.State("flora");
        double mineralReserve = new[] { first, second }.Sum(e => e.Require("flora.plant").Read<double>("mineralReserve"));
        Assert.Equal(flora.Read<double>("mineralsDrawn"), flora.Read<double>("mineralsConverted") +
            flora.Read<double>("mineralsReturned") + mineralReserve, 11);
    }

    [Fact]
    public void MatureCrownsShadeTheirLocalNeighborsButDoNotShadeThemselves()
    {
        var world = new RuntimeWorld { Agent = null! };
        var small = Plant(world, new(7.5, 15), .22);
        var adult = Plant(world, new(8.5, 15), .88);
        var outside = Plant(world, new(20, 15), .22);
        var control = world.Copy();
        var reorder = world.Copy();
        reorder.Entities.Reverse();
        Grow(new { crowdingRadius = 8.0 })(control);
        var grow = Grow(new { crowdingRadius = 8.0, canopyShadeStrength = .9 });
        grow(world);
        grow(reorder);

        double Share(RuntimeEntity plant) => plant.Require("flora.plant").Read<double>("lightShare");
        Assert.True(Share(small) < Share(adult));
        Assert.True(Mass(small) < Mass(control.Entities.Single(x => x.Id == small.Id)));
        Assert.Equal(1, Share(outside));
        Assert.Equal(Mass(control.Entities.Single(x => x.Id == outside.Id)), Mass(outside));
        foreach (var plant in world.Entities)
        {
            var other = reorder.Entities.Single(x => x.Id == plant.Id);
            Assert.Equal(Share(plant), Share(other));
            Assert.Equal(Mass(plant), Mass(other));
        }
    }

    [Fact]
    public void CanopyUpgradeKeepsIdentityAndRestoresDuringTransition()
    {
        using var packages = new GardenTests.GardenPackages(floraSettings: new
        {
            canopyShadeStrength = .9, canopyRampSeconds = 12.0, habitatDiagnostics = true
        });
        using var session = new RuntimeSession(packages.Options);
        Assert.True(session.Activate(new("legacy", [new("flora", "1.0.0")])).Accepted);
        session.AdvanceWorld();
        var prior = session.Snapshot();
        var result = session.Activate(new("canopy", [new("flora", GardenTests.FloraVersion)]));
        Assert.True(result.Accepted, result.Message);
        var next = session.Snapshot();
        Assert.Equal(prior.Age, next.Age);
        Assert.Equal(prior.Entities.Select(x => (x.Id, x.Position)), next.Entities.Select(x => (x.Id, x.Position)));
        Assert.Equal(prior.Time, next.ModuleState["flora"].Read<double>("canopyStartedAt"));
        session.AdvanceWorld();
        GardenTests.AssertExactContinuation(session);
    }

    private static RuntimeEntity Plant(RuntimeWorld world, Position at, double mass, double seedIn = 100)
    {
        var plant = world.CreateEntity(at);
        var state = plant.Components["flora.plant"] = new();
        state.Write("biomass", mass);
        state.Write("seedInSeconds", seedIn);
        return plant;
    }

    private static Action<RuntimeWorld> Grow(object settings)
    {
        const string assembly = "ArtificialLife.Modules.Garden";
        var path = Path.Combine(RuntimeDefaults.RepositoryRoot(), "src", assembly, "bin", "Release", "net10.0", assembly + ".dll");
        var type = Assembly.LoadFrom(path).GetType(assembly + ".RuntimeFlora", throwOnError: true)!;
        var manifest = new ModuleManifest("flora", "test", 1, "test.dll", type.FullName!)
        { Settings = JsonSerializer.SerializeToElement(settings) };
        var module = (IRuntimeModule)Activator.CreateInstance(type)!;
        var builder = new ModuleBuilder(manifest, new TypeRegistry(8), new TypeRegistry(8));
        module.Register(builder);
        return Assert.Single(builder.Systems).Update;
    }
}
