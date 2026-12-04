using System.Reflection;
using System.Text.Json;
using ArtificialLife.Application;
using ArtificialLife.Core;
using ArtificialLife.Modules.SeedRefugia;
using Xunit;

namespace ArtificialLife.Tests;

public sealed class SeedRefugiaTests
{
    [Fact]
    public void CoolingFollowsActualLocalWetnessWithoutAddingWaterOrObjects()
    {
        using var module = new RuntimeSeedRefugia();
        var manifest = new ModuleManifest("seed-refugia", "test", 1, "test.dll", typeof(RuntimeSeedRefugia).FullName!);
        var builder = new ModuleBuilder(manifest, new TypeRegistry(8), new TypeRegistry(8));
        module.Register(builder);
        var world = new RuntimeWorld { Agent = null! };
        var cell = world.CreateEntity(new(40, 40));
        var ground = cell.Components["water-cycle.ground"] = new();
        var shade = cell.Components["seed-refugia.cooling"] = new();
        Assert.Single(builder.Components).Initialize(world, cell, shade);
        var step = Assert.Single(builder.Systems).Update;
        ground.Write("wetness", .84);
        step(world);
        Assert.InRange(shade.Read<double>("relief"), 5.9, 6);
        Assert.Equal(.84, ground.Read<double>("wetness"));
        Assert.Single(world.Entities);
        ground.Write("wetness", .45);
        step(world);
        Assert.Equal(0, shade.Read<double>("relief"));
    }

    [Fact]
    public void FloraBenefitsLocallyNearWarmWetSoilButDoesNotChangeDistantPlants()
    {
        var world = new RuntimeWorld { Agent = null! };
        var hot = Plant(world, new(40, 40));
        var cold = Plant(world, new(80, 80));
        var emitter = world.CreateEntity(hot.Position).Components["temperature.emitter"] = new();
        emitter.Write("radius", 3.0);
        emitter.Write("strength", 24.0);
        var cell = world.CreateEntity(hot.Position);
        cell.Components["water-cycle.ground"] = new();
        cell.Require("water-cycle.ground").Write("width", 24.0);
        hot.Require("flora.plant").Write("establishingUntilAge", 200L);
        var baseline = world.Copy();
        var mature = world.Copy();
        cell.Components["seed-refugia.cooling"] = new();
        cell.Require("seed-refugia.cooling").Write("relief", 6.0);
        var step = Grow();
        step(world);
        step(baseline);
        var adult = mature.Entities.Single(e => e.Id == hot.Id);
        adult.Require("flora.plant").Values.Remove("establishingUntilAge");
        mature.Entities.Single(e => e.Id == cell.Id).Components["seed-refugia.cooling"] = cell.Require("seed-refugia.cooling");
        step(mature);
        Assert.Equal(baseline.Entities.Single(e => e.Id == hot.Id).Require("flora.plant").Read<double>("netGrowthPerSecond"),
            adult.Require("flora.plant").Read<double>("netGrowthPerSecond"));
        Assert.True(hot.Require("flora.plant").Read<double>("netGrowthPerSecond") > 0);
        Assert.True(baseline.Entities.Single(e => e.Id == hot.Id).Require("flora.plant").Read<double>("netGrowthPerSecond") < 0);
        Assert.Equal(cold.Require("flora.plant").Read<double>("biomass"),
            baseline.Entities.Single(e => e.Id == cold.Id).Require("flora.plant").Read<double>("biomass"));
        Assert.Equal(baseline.Entities.Count, world.Entities.Count);

        var restored = JsonSerializer.Deserialize<RuntimeWorld>(JsonSerializer.Serialize(world))!;
        for (int i = 0; i < 10; i++) { step(world); step(restored); }
        Assert.Equal(JsonSerializer.Serialize(world), JsonSerializer.Serialize(restored));
    }

    [Fact]
    public void NaturalOffspringReceivesAWindowButTheParentDoesNot()
    {
        var world = new RuntimeWorld { Agent = null! };
        var parent = Plant(world, new(50, 50));
        var data = parent.Require("flora.plant");
        data.Write("biomass", 1.0);
        data.Write("seedInSeconds", 0.0);
        var cell = world.CreateEntity(new(50, 50));
        cell.Components["water-cycle.ground"] = new();
        cell.Components["seed-refugia.cooling"] = new();
        Grow(heritableDispersal: true)(world);
        var offspring = world.Entities.Single(e => e.Id != parent.Id && e.Components.ContainsKey("flora.plant"));
        Assert.Equal(200L, offspring.Require("flora.plant").Read<long>("establishingUntilAge"));
        Assert.False(data.Values.ContainsKey("establishingUntilAge"));
    }

    private static RuntimeEntity Plant(RuntimeWorld world, Position at)
    {
        var plant = world.CreateEntity(at);
        var state = plant.Components["flora.plant"] = new();
        state.Write("biomass", 0.3);
        state.Write("seedInSeconds", 100.0);
        return plant;
    }

    private static Action<RuntimeWorld> Grow(bool heritableDispersal = false)
    {
        const string assembly = "ArtificialLife.Modules.Garden";
        var path = Path.Combine(RuntimeDefaults.RepositoryRoot(), "src", assembly, "bin", "Release", "net10.0", assembly + ".dll");
        var type = Assembly.LoadFrom(path).GetType(assembly + ".RuntimeFlora", throwOnError: true)!;
        var manifest = new ModuleManifest("flora", "test", 1, "test.dll", type.FullName!)
        { Settings = JsonSerializer.SerializeToElement(new { heritableDispersal }) };
        var module = (IRuntimeModule)Activator.CreateInstance(type)!;
        var builder = new ModuleBuilder(manifest, new TypeRegistry(8), new TypeRegistry(8));
        module.Register(builder);
        return Assert.Single(builder.Systems).Update;
    }
}
