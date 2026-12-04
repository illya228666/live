using System.Text.Json;
using ArtificialLife.Core;
using ArtificialLife.Modules.WaterCycle;
using Xunit;

namespace ArtificialLife.Tests;

public sealed class WaterCycleTests
{
    [Fact]
    public void RainMovesAcrossTheMapAndLeavesAConservedWetTrail()
    {
        using var module = new RuntimeWaterCycle();
        var world = new RuntimeWorld();
        module.Migrate(world, null);
        var step = Step(module);
        var cloud = world.Entities.Single(e => e.Components.ContainsKey("water-cycle.cloud"));
        var start = cloud.Position;
        double total = world.State("water-cycle").Read<double>("totalWater");
        for (int i = 0; i < 720; i++)
        {
            step(world);
            var ground = Ground(world);
            Assert.All(ground, amount => Assert.InRange(amount, 0, 1));
            Assert.Equal(total, ground.Sum() + world.State("water-cycle").Read<double>("vapor"), 10);
            Assert.True(world.Contains(cloud.Position));
            if (i == 39) Assert.True(cloud.Position.DistanceTo(start) > 20);
        }
        Assert.Equal(36, Ground(world).Length);
        Assert.True(Ground(world).Max() - Ground(world).Min() > .2);
        Assert.True(world.State("water-cycle").Read<double>("precipitated") > 0);
        Assert.True(world.State("water-cycle").Read<double>("evaporated") > 0);
    }

    [Fact]
    public void HeatDriesASiteAndWaterReturnsToTheAtmosphere()
    {
        using var module = new RuntimeWaterCycle();
        var cool = new RuntimeWorld();
        module.Migrate(cool, null);
        var hot = cool.Copy();
        var drySite = hot.Entities.First(e => e.Components.ContainsKey("water-cycle.ground"));
        var emitter = hot.CreateEntity(drySite.Position).Components["temperature.emitter"] = new();
        emitter.Write("radius", 2.0);
        emitter.Write("strength", 40.0);
        var step = Step(module);
        step(cool);
        step(hot);
        Assert.True(Ground(hot)[0] < Ground(cool)[0]);
        Assert.True(hot.State("water-cycle").Read<double>("evaporated") >
            cool.State("water-cycle").Read<double>("evaporated"));
    }

    [Fact]
    public void MigrationDoesNotRefillTheWorldAndSerializationContinuesExactly()
    {
        using var module = new RuntimeWaterCycle();
        var manifest = Manifest();
        var world = new RuntimeWorld { Agent = null! };
        module.Migrate(world, null);
        var step = Step(module);
        for (int i = 0; i < 25; i++) step(world);
        var reloaded = JsonSerializer.Deserialize<RuntimeWorld>(JsonSerializer.Serialize(world))!;
        module.Migrate(reloaded, manifest);
        for (int i = 0; i < 265; i++) { step(world); step(reloaded); }
        Assert.Equal(JsonSerializer.Serialize(world), JsonSerializer.Serialize(reloaded));
    }

    private static double[] Ground(RuntimeWorld world) => world.Entities
        .Where(e => e.Components.ContainsKey("water-cycle.ground"))
        .Select(e => e.Require("water-cycle.ground").Read<double>("wetness")).ToArray();

    private static ModuleManifest Manifest() =>
        new("water-cycle", "test", 1, "test.dll", typeof(RuntimeWaterCycle).FullName!);

    private static Action<RuntimeWorld> Step(IRuntimeModule module)
    {
        var builder = new ModuleBuilder(Manifest(), new TypeRegistry(8), new TypeRegistry(8));
        module.Register(builder);
        return Assert.Single(builder.Systems).Update;
    }
}
