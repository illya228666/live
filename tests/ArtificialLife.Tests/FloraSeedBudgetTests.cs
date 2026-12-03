using System.Reflection;
using System.Text.Json;
using ArtificialLife.Application;
using ArtificialLife.Core;
using Xunit;

namespace ArtificialLife.Tests;

public sealed class FloraSeedBudgetTests
{
    [Fact]
    public void GrowthFundsASeedWithoutSubtractingTheBudgetTwice()
    {
        using var packages = new GardenTests.GardenPackages();
        using var flora = Load(packages.Options);
        var builder = Build(flora, .5);
        var tick = Assert.Single(builder.Systems).Update;
        var world = new RuntimeWorld();
        flora.Migrate(world, null);
        var parent = Plant(world, new(50, 50), 0.76);
        double initial = parent.Read<double>("biomass");
        tick(world);
        Assert.Equal(0.006, parent.Read<double>("seedReserveMass"), 10);
        Assert.Equal(initial + 0.012, parent.Read<double>("biomass") + parent.Read<double>("seedReserveMass"), 10);

        for (int i = 0; i < 80 && world.Entities.Count == 1; i++) tick(world);
        var child = Assert.Single(world.Entities.Skip(1)).Require("flora.plant");
        Assert.InRange(child.Read<double>("biomass"), 0.17, 0.23);
        Assert.Equal(0, parent.Read<double>("seedReserveMass"));
        Assert.True(parent.Read<double>("biomass") > 0.95);
        var state = world.State("flora");
        Assert.Equal(.24, state.Read<double>("seedReserveAllocated"), 12);
        Assert.Equal(.24, state.Read<double>("seedReserveSpent"), 12);
    }

    [Fact]
    public void FailedDispersalAndStressDoNotCreateOrSpendSeedMass()
    {
        using var packages = new GardenTests.GardenPackages();
        using var flora = Load(packages.Options);
        var tick = Assert.Single(Build(flora, .5).Systems).Update;
        var world = new RuntimeWorld { Options = new WorldOptions { Width = 2, Height = 2 } };
        flora.Migrate(world, null);
        var parent = Plant(world, new(1, 1), .78);
        parent.Write("seedReserveMass", .24);
        tick(world);
        Assert.Single(world.Entities);
        Assert.Equal(.24, parent.Read<double>("seedReserveMass"));
        Assert.Equal(1, world.State("flora").Read<long>("seedAttemptsOutOfBounds"));
        Assert.Equal(0, world.State("flora").Read<double>("seedReserveSpent"));

        var heat = world.CreateEntity(new(1, 1)).Components["temperature.emitter"] = new();
        heat.Write("strength", 64.0); heat.Write("radius", 5.0);
        parent.Write("biomass", 0.001);
        tick(world);
        Assert.Equal(0, world.State("flora").Read<double>("seedReserveAllocated"));
        Assert.DoesNotContain(world.Entities, e => e.Components.ContainsKey("flora.plant"));
        Assert.Equal(.24, world.State("flora").Read<double>("seedReserveReleased"));
        Assert.Equal(.24, world.State("flora").Read<double>("seedReserveExternalized"));
    }

    [Fact]
    public void DisablingAllocationReturnsTheExistingStockInsteadOfDroppingIt()
    {
        using var packages = new GardenTests.GardenPackages();
        using var flora = Load(packages.Options);
        var builder = Build(flora, 0);
        var world = new RuntimeWorld();
        var plant = Plant(world, new(1, 1), .95);
        plant.Write("seedReserveMass", .24);
        flora.Migrate(world, builder.Manifest);
        Assert.Equal(1, plant.Read<double>("biomass"));
        Assert.False(plant.Values.ContainsKey("seedReserveMass"));
        Assert.Equal(.19, world.State("flora").Read<double>("seedReserveExternalized"), 12);
    }

    private static IRuntimeModule Load(RuntimeOptions options)
    {
        var catalog = new PackageCatalog(options.PackageRoot);
        var package = new PackageReference("flora", GardenTests.FloraVersion);
        var manifest = catalog.Read(package);
        var assembly = Assembly.Load(File.ReadAllBytes(Path.Combine(catalog.DirectoryFor(package), manifest.Assembly)));
        return (IRuntimeModule)Activator.CreateInstance(assembly.GetType(manifest.EntryType, throwOnError: true)!)!;
    }

    private static ModuleBuilder Build(IRuntimeModule module, double fraction)
    {
        var manifest = new ModuleManifest("flora", "1.0.0", 1, "garden.dll", module.GetType().FullName!)
        {
            Settings = JsonSerializer.SerializeToElement(new { heritableDispersal = true, seedAllocationFraction = fraction })
        };
        var builder = new ModuleBuilder(manifest, new TypeRegistry(8), new TypeRegistry(8));
        module.Register(builder);
        return builder;
    }

    private static ComponentData Plant(RuntimeWorld world, Position position, double biomass)
    {
        var data = world.CreateEntity(position).Components["flora.plant"] = new();
        data.Write("biomass", biomass);
        return data;
    }
}
