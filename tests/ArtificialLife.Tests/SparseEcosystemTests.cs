using System.Reflection;
using System.Text.Json;
using ArtificialLife.Application;
using ArtificialLife.Core;
using Xunit;

namespace ArtificialLife.Tests;

public sealed class SparseEcosystemTests
{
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
