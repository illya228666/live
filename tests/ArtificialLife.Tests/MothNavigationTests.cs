using System.Reflection;
using System.Text.Json;
using ArtificialLife.Application;
using ArtificialLife.Core;
using Xunit;

namespace ArtificialLife.Tests;

public sealed partial class MothLifecycleTests
{
    [Fact]
    public void AFlowerCanFundOnlyOnePickupDuringRecovery()
    {
        using var packages = new GardenTests.GardenPackages();
        var manifest = PublishLocalNavigation(packages.Options.PackageRoot) with
        {
            Settings = JsonSerializer.SerializeToElement(new
            {
                mothLifecycle = true, mothLocalNavigation = true, flowerRecoverySeconds = 32,
                flowerMass = .14, pickupMass = .022
            })
        };
        using var module = LoadNavigation(packages.Options.PackageRoot, manifest);
        var builder = new ModuleBuilder(manifest, new TypeRegistry(8), new TypeRegistry(8));
        module.Register(builder);
        var world = new RuntimeWorld { Agent = null! };
        var site = new Position(20, 20);
        AddNavigatingMoth(world, site, 0);
        AddNavigatingMoth(world, site, 0);
        var donor = AddFlower(world, site, .2);
        module.Migrate(world, manifest);
        var step = Assert.Single(builder.Systems).Update;
        step(world);
        Assert.Equal(.178, donor.Require("flora.plant").Read<double>("biomass"), 11);
        Assert.Equal(1, world.State("pollination").Read<int>("searchingMoths"));
        Assert.Equal(32, donor.Require("pollination.bloom").Read<double>("nextPickupAt"));
        AssertBalances(world, withSoil: false);
    }

    [Fact]
    public void MothReintroductionIsLocalPaidAndNeverRepeated()
    {
        using var packages = new GardenTests.GardenPackages();
        var old = PublishLocalNavigation(packages.Options.PackageRoot);
        var manifest = old with { Settings = JsonSerializer.SerializeToElement(new
            { mothLifecycle = true, mothLocalNavigation = true, reintroduceFromForage = true }) };
        using var module = LoadNavigation(packages.Options.PackageRoot, manifest);
        var builder = new ModuleBuilder(manifest, new TypeRegistry(8), new TypeRegistry(8));
        module.Register(builder);
        var world = new RuntimeWorld { Agent = null! };
        var state = world.State("pollination");
        state.Version = 2;
        var donor = AddFlower(world, new(5, 5), .4);
        var distant = AddFlower(world, new(75, 75), .2);
        module.Migrate(world, old);
        var release = Assert.Single(builder.Finalizers);
        release(world);
        Assert.Equal(.245, donor.Require("flora.plant").Read<double>("biomass"), 12);
        Assert.Equal(.2, distant.Require("flora.plant").Read<double>("biomass"));
        Assert.Equal(.155, state.Read<double>("reintroductionMass"), 12);
        AssertBalances(world, withSoil: false);
        var moth = Assert.Single(world.Entities, e => e.Components.ContainsKey("pollination.moth"));
        world.Entities.Remove(moth);
        donor.Require("flora.plant").Write("biomass", 1.0);
        module.Migrate(world, old);
        release(world);
        Assert.DoesNotContain(world.Entities, e => e.Components.ContainsKey("pollination.moth"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MothCannotUseDistantTargetButFindsFlowersWhileFlying(bool carrying)
    {
        using var packages = new GardenTests.GardenPackages();
        var manifest = PublishLocalNavigation(packages.Options.PackageRoot);
        using var module = LoadNavigation(packages.Options.PackageRoot, manifest);
        var builder = new ModuleBuilder(manifest, new TypeRegistry(8), new TypeRegistry(8));
        module.Register(builder);
        var world = new RuntimeWorld { Options = new WorldOptions { TimeStep = 0.25 } };
        var moth = AddNavigatingMoth(world, new Position(20, 20), 0);
        var data = moth.Require("pollination.moth");
        var distant = AddFlower(world, new Position(40, 20), carrying ? 0.40 : 0.96);
        AddFlower(world, new Position(30, 20), carrying ? 0.96 : 0.40);
        if (!carrying) AddFlower(world, new Position(39, 21), 0.40);
        data.Write("target", distant.Id);
        var state = world.State("pollination");
        if (carrying)
        {
            data.Write("cargo", 0.04);
            state.Write("cargoInitial", 0.04);
        }
        module.Migrate(world, manifest);
        var step = Assert.Single(builder.Systems).Update;

        step(world);
        Assert.Equal(0, data.Read<long>("target"));
        Assert.Equal(1, state.Read<int>("searchingMoths"));
        Assert.InRange(data.Read<double>("heading"), -0.175, 0.175);
        Assert.Equal(1.5, state.Read<double>("searchDistance"), 12);
        Assert.Equal(1.5, state.Read<double>("flightDistance"), 12);
        Assert.Equal(0.00015, state.Read<double>("flightExpenditure"), 12);
        Assert.Equal(0.0896, data.Read<double>("reserve"), 12);
        AssertBalances(world, withSoil: false);
        for (int i = 0; i < 40 && state.Read<double>("cargoDeposited") == 0; i++)
        {
            step(world);
            AssertBalances(world, withSoil: false);
        }
        Assert.Equal(!carrying, state.Read<double>("cargoCollected") > 0);
        Assert.True(state.Read<double>("cargoDeposited") > 0);
        Assert.True(state.Read<double>("flightDistance") > state.Read<double>("searchDistance"));
    }

    [Theory]
    [InlineData(100, 99)]
    [InlineData(2, 1)]
    public void SearchReflectsAtWorldBoundsAndChargesForPathLength(double extent, double startingX)
    {
        using var packages = new GardenTests.GardenPackages();
        var manifest = PublishLocalNavigation(packages.Options.PackageRoot);
        using var module = LoadNavigation(packages.Options.PackageRoot, manifest);
        var builder = new ModuleBuilder(manifest, new TypeRegistry(8), new TypeRegistry(8));
        module.Register(builder);
        var world = new RuntimeWorld { Options = new WorldOptions { Width = extent, Height = extent } };
        var start = new Position(startingX, extent / 2);
        var moth = AddNavigatingMoth(world, start, 0);
        module.Migrate(world, manifest);

        Assert.Single(builder.Systems).Update(world);
        Assert.True(world.Contains(moth.Position));
        Assert.True(Math.Cos(moth.Require("pollination.moth").Read<double>("heading")) < 0);
        Assert.True(start.DistanceTo(moth.Position) < 6);
        var state = world.State("pollination");
        Assert.Equal(6, state.Read<double>("searchDistance"), 12);
        Assert.Equal(0.0006, state.Read<double>("flightExpenditure"), 12);
        AssertBalances(world, withSoil: false);
    }

    [Fact]
    public void LocalNavigationContinuesFromAnArchivedLifecycleCheckpoint()
    {
        using var packages = new GardenTests.GardenPackages();
        var options = packages.Options;
        var candidate = PublishLocalNavigation(options.PackageRoot);
        using var legacy = new RuntimeSession(options);
        var old = legacy.Activate(new("lifecycle", [new("flora", GardenTests.FloraVersion),
            new("grazing", "1.0.0"), new("soil", "1.0.0"), new("pollination", "1.2.0")]));
        Assert.True(old.Accepted, old.Message);
        for (int i = 0; i < 200; i++) legacy.AdvanceWorld();

        string checkpoint = Path.Combine(Path.GetTempPath(), "live-moth-navigation-" + Guid.NewGuid().ToString("N"));
        try
        {
            var before = legacy.Snapshot();
            string generation = WorldCheckpoint.Save(checkpoint, legacy);
            new RuntimePackageImporter(Path.Combine(generation, "packages")).Import([
                Path.Combine(options.PackageRoot, "pollination", candidate.Version)
            ]);
            using var world = WorldCheckpoint.Open(checkpoint);
            var upgraded = world.Activate(new("local", [new("pollination", candidate.Version)]));
            Assert.True(upgraded.Accepted, upgraded.Message);
            var after = world.Snapshot();
            Assert.Equal(before.Age, after.Age);
            Assert.Equal(JsonSerializer.Serialize(before.Entities), JsonSerializer.Serialize(after.Entities));
            Assert.Equal(JsonSerializer.Serialize(before.ModuleState), JsonSerializer.Serialize(after.ModuleState));
            Assert.Equal(0, world.CaptureMetrics()["pollination:flightDistance"]);
            for (int i = 0; i < 1000 && world.CaptureMetrics()["pollination:searchDistance"] == 0; i++) world.AdvanceWorld();
            Assert.True(world.CaptureMetrics()["pollination:searchDistance"] > 0);
            GardenTests.AssertExactContinuation(world);
        }
        finally { Directory.Delete(checkpoint, true); }
    }

    private static RuntimeEntity AddNavigatingMoth(RuntimeWorld world, Position position, double heading)
    {
        world.State("pollination").Version = 2;
        var moth = world.CreateEntity(position);
        var data = moth.Components["pollination.moth"] = new ComponentData { Version = 2 };
        data.Write("heading", heading);
        return moth;
    }

    private static IRuntimeModule LoadNavigation(string root, ModuleManifest manifest)
    {
        var file = Path.Combine(root, "pollination", manifest.Version, manifest.Assembly);
        var assembly = Assembly.Load(File.ReadAllBytes(file));
        return (IRuntimeModule)Activator.CreateInstance(assembly.GetType(manifest.EntryType, throwOnError: true)!)!;
    }

    private static ModuleManifest PublishLocalNavigation(string root)
    {
        var legacy = PublishLifecycle(root);
        var manifest = legacy with { Version = "1.3.0", Settings = JsonSerializer.SerializeToElement(
            new { mothLifecycle = true, mothLocalNavigation = true }) };
        var catalog = new PackageCatalog(root);
        string target = catalog.DirectoryFor(new("pollination", manifest.Version));
        Directory.CreateDirectory(target);
        GardenTests.GardenPackages.CopyLogic(catalog.DirectoryFor(new("pollination", legacy.Version)), target, manifest);
        WorldCheckpoint.Atomic(Path.Combine(target, "module.json"), manifest);
        return manifest;
    }
}
