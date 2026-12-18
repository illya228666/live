using System.Reflection;
using System.Text.Json;
using ArtificialLife.Application;
using ArtificialLife.Core;
using ArtificialLife.Modules.Evolution;
using Xunit;

namespace ArtificialLife.Tests;

public sealed partial class MothLifecycleTests
{
    [Fact]
    public void ReproducingMothUsesSharedEvolutionAndPreservesMass()
    {
        using var packages = new GardenTests.GardenPackages();
        var manifest = PublishLifecycle(packages.Options.PackageRoot);
        var path = Path.Combine(packages.Options.PackageRoot, "pollination", manifest.Version, manifest.Assembly);
        var assembly = Assembly.Load(File.ReadAllBytes(path));
        using var pollination = (IRuntimeModule)Activator.CreateInstance(assembly.GetType(manifest.EntryType, throwOnError: true)!)!;
        var builder = new ModuleBuilder(manifest, new TypeRegistry(8), new TypeRegistry(8));
        pollination.Register(builder);
        var world = new RuntimeWorld { Options = new WorldOptions { TimeStep = .25 } };
        world.State("pollination").Version = 2;
        var parent = world.CreateEntity(new(20, 20));
        parent.Components["pollination.moth"] = new() { Version = 2 };
        AddFlower(world, parent.Position, .99);
        pollination.Migrate(world, manifest);
        parent.Require("pollination.moth").Write("reserve", .16);
        world.State("pollination").Write("lifeInitialMass", .225);
        using IRuntimeModule evolutionModule = new RuntimeEvolution();
        var evolution = (IEvolution)evolutionModule;
        var evolutionBuilder = new ModuleBuilder(new("evolution", "test", 1, "", "")
        {
            Settings = JsonSerializer.SerializeToElement(new { mutationProbability = 1, branchThreshold = .01 })
        }, new TypeRegistry(8), new TypeRegistry(8));
        evolutionModule.Register(evolutionBuilder);
        evolutionModule.Migrate(world, null);
        world.Services = new Dictionary<Type, object>
        {
            [typeof(IEvolution)] = evolution,
            [typeof(PartCatalogue)] = new PartCatalogue([.. builder.PhysicalParts, .. evolutionBuilder.PhysicalParts])
        };
        Assert.Single(builder.Systems).Update(world);
        var child = Assert.Single(world.Entities, e => e.Id != parent.Id && e.Components.ContainsKey("pollination.moth"));
        Assert.NotNull(EvolutionData.Read(child));
        Assert.Contains(world.EvolutionHistory, e => e.Kind == "mutation");
        AssertBalances(world, withSoil: false);
    }

    [Fact]
    public void MothsCanReproduceFromFiniteFlowersThenStarveWithoutRespawn()
    {
        using var packages = new GardenTests.GardenPackages();
        var manifest = PublishLifecycle(packages.Options.PackageRoot);
        var assembly = Assembly.Load(File.ReadAllBytes(Path.Combine(packages.Options.PackageRoot, "pollination", manifest.Version, manifest.Assembly)));
        using var pollination = (IRuntimeModule)Activator.CreateInstance(assembly.GetType(manifest.EntryType, throwOnError: true)!)!;
        var builder = new ModuleBuilder(manifest, new TypeRegistry(8), new TypeRegistry(8));
        pollination.Register(builder);
        var world = new RuntimeWorld { Options = new WorldOptions { TimeStep = 0.25 } };
        var state = world.State("pollination");
        state.Version = 2;
        var parent = world.CreateEntity(new Position(20, 20));
        parent.Components["pollination.moth"] = new ComponentData { Version = 2 };
        const double donorMass = 0.99, receiverMass = 0.45;
        var donor = AddFlower(world, parent.Position, donorMass);
        var receiver = AddFlower(world, new Position(21, 20), receiverMass);
        using var soil = (IRuntimeModule)Activator.CreateInstance(assembly.GetType("ArtificialLife.Modules.Garden.RuntimeSoil", throwOnError: true)!)!;
        var soilManifest = new ModuleManifest("soil", "1.0.0", 1, manifest.Assembly, soil.GetType().FullName!);
        var soilBuilder = new ModuleBuilder(soilManifest, new TypeRegistry(8), new TypeRegistry(8));
        soil.Register(soilBuilder);
        soil.Migrate(world, null);
        pollination.Migrate(world, manifest);
        double initialLife = state.Read<double>("lifeInitialMass");

        var step = Assert.Single(builder.Systems).Update;
        var mineralize = Assert.Single(soilBuilder.Systems).Update;
        for (int i = 0; i < 200 && state.Read<long>("births") == 0; i++)
        {
            step(world);
            mineralize(world);
            AssertBalances(world, withSoil: true);
            Assert.Equal(donorMass + receiverMass, donor.Require("flora.plant").Read<double>("biomass") +
                receiver.Require("flora.plant").Read<double>("biomass") + state.Read<double>("cargoCollected") -
                state.Read<double>("cargoDeposited"), 11);
        }
        Assert.Equal(1, state.Read<long>("births"));
        Assert.True(state.Read<double>("cargoDeposited") > 0);
        Assert.True(state.Read<double>("cargoConsumed") > 0);
        var child = Assert.Single(world.Entities, e => e.Id != parent.Id && e.Components.ContainsKey("pollination.moth"));
        Assert.Equal(0.065, child.Require("pollination.moth").Read<double>("bodyMass"));
        Assert.Equal(0.035, child.Require("pollination.moth").Read<double>("reserve"));

        world.Entities.Remove(donor);
        world.Entities.Remove(receiver);
        for (int i = 0; i < 1500; i++)
        {
            step(world);
            mineralize(world);
            AssertBalances(world, withSoil: true);
        }
        Assert.Empty(world.Entities);
        Assert.Equal(2, state.Read<long>("deaths"));
        Assert.Equal(1, state.Read<long>("births"));
        Assert.Equal(initialLife, state.Read<double>("lifeInitialMass"));
        Assert.Equal(0.13, state.Read<double>("deadMothMass"), 11);
    }

    [Fact]
    public void StarvationAccountsForUndeliveredLoadAtTheTimestepBoundary()
    {
        using var packages = new GardenTests.GardenPackages();
        var manifest = PublishLifecycle(packages.Options.PackageRoot);
        var assembly = Assembly.Load(File.ReadAllBytes(Path.Combine(packages.Options.PackageRoot, "pollination", manifest.Version, manifest.Assembly)));
        using var module = (IRuntimeModule)Activator.CreateInstance(assembly.GetType(manifest.EntryType, throwOnError: true)!)!;
        var builder = new ModuleBuilder(manifest, new TypeRegistry(8), new TypeRegistry(8));
        module.Register(builder);
        var world = new RuntimeWorld { Options = new WorldOptions { TimeStep = 90 } };
        var state = world.State("pollination");
        state.Version = 2;
        state.Write("cargoInitial", 0.04);
        var moth = world.CreateEntity(new Position(20, 20));
        var data = new ComponentData { Version = 2 };
        moth.Components["pollination.moth"] = data;
        data.Write("cargo", 0.04);
        module.Migrate(world, manifest);
        Assert.Single(builder.Systems).Update(world);

        Assert.Empty(world.Entities);
        Assert.Equal(1, state.Read<long>("deaths"));
        Assert.Equal(0.04, state.Read<double>("cargoReleased"));
        Assert.Equal(0.09, state.Read<double>("metabolicWaste"));
        AssertBalances(world, withSoil: false);
    }

    [Fact]
    public void FreshFoundersLastThroughTheFirstFoodSpawnAndWakeOnce()
    {
        using var packages = new GardenTests.GardenPackages();
        var source = packages.Options;
        var options = source with { World = new WorldOptions() };
        var manifest = PublishLifecycle(options.PackageRoot);
        using var world = new RuntimeSession(options);
        var activated = world.Activate(new("fresh-life", [
            new("flora", GardenTests.FloraVersion), new("grazing", "1.0.0"), new("soil", "1.0.0"), new("pollination", manifest.Version)]));
        Assert.True(activated.Accepted, activated.Message);
        for (int i = 0; i < 200; i++) world.AdvanceWorld();
        var firstFood = world.CaptureMetrics();
        Assert.Equal(1, firstFood["flora:foodSpawned"]);
        Assert.Equal(6, firstFood["pollination:dormantFounders"]);
        Assert.Equal(0, firstFood["pollination:metabolicWaste"]);
        Assert.Equal(6 * 0.155, firstFood["pollination:lifeInitialMass"], 12);
        var founderIds = world.Snapshot().Entities.Where(e => e.Components.ContainsKey("pollination.moth")).Select(e => e.Id).ToArray();

        for (int i = 0; i < 1000 && world.CaptureMetrics()["pollination:dormantFounders"] > 0; i++)
            world.AdvanceWorld();
        var awakened = world.CaptureMetrics();
        Assert.Equal(0, awakened["pollination:dormantFounders"]);
        Assert.Equal(6, awakened["pollination:moths"]);
        Assert.True(awakened["pollination:metabolicWaste"] > 0);
        Assert.Equal(firstFood["pollination:lifeInitialMass"], awakened["pollination:lifeInitialMass"]);
        Assert.Equal(founderIds, world.Snapshot().Entities.Where(e => e.Components.ContainsKey("pollination.moth")).Select(e => e.Id));
    }

    [Fact]
    public void LifecycleUpgradeRetainsSixMothsAndExistingTransportInArchivedWorld()
    {
        using var packages = new GardenTests.GardenPackages();
        var config = packages.Options;
        var candidate = PublishLifecycle(config.PackageRoot);
        using var original = new RuntimeSession(config);
        var installed = original.Activate(new("cargo", [
            new("flora", GardenTests.FloraVersion), new("grazing", "1.0.0"), new("pollination", "1.1.0")]));
        Assert.True(installed.Accepted, installed.Message);
        for (int i = 0; i < 1400; i++) original.AdvanceWorld();
        var metrics = original.CaptureMetrics();
        Assert.Equal(6, metrics["pollination:moths"]);
        Assert.True(metrics["pollination:cargoCollected"] > 0);

        string checkpoint = Path.Combine(Path.GetTempPath(), "live-moth-legacy-" + Guid.NewGuid().ToString("N"));
        try
        {
            string generation = WorldCheckpoint.Save(checkpoint, original);
            new RuntimePackageImporter(Path.Combine(generation, "packages")).Import([Path.Combine(config.PackageRoot, "pollination", candidate.Version)]);
            using var world = WorldCheckpoint.Open(checkpoint);
            var before = world.Snapshot();
            var upgraded = world.Activate(new("life", [new("pollination", candidate.Version)]));
            Assert.True(upgraded.Accepted, upgraded.Message);
            var after = world.Snapshot();
            Assert.Equal(before.Age, after.Age);
            Assert.Equal(before.Entities.Select(e => (e.Id, e.Position)), after.Entities.Select(e => (e.Id, e.Position)));
            foreach (var old in before.Entities.Where(e => e.Components.ContainsKey("pollination.moth")))
            {
                var moth = after.Entities.Single(e => e.Id == old.Id).Components["pollination.moth"];
                foreach (var (name, value) in old.Components["pollination.moth"].Values)
                    Assert.True(JsonElement.DeepEquals(value, moth.Values[name]));
            }
            var migrated = world.CaptureMetrics();
            foreach (var (key, value) in metrics.Where(pair => pair.Key.StartsWith("pollination:", StringComparison.Ordinal)))
                Assert.Equal(value, migrated[key]);
            Assert.Equal(6 * 0.155, migrated["pollination:lifeInitialMass"], 12);
            for (int i = 0; i < 400; i++) world.AdvanceWorld();
            AssertBalances(WorldCheckpoint.Read(WorldCheckpoint.Save(checkpoint, world)).World, withSoil: false);
            GardenTests.AssertExactContinuation(world);
        }
        finally { Directory.Delete(checkpoint, true); }
    }

    [Fact]
    public void ConfiguredMaintenanceUsesSimulationTimeAndConservesMass()
    {
        using var packages = new GardenTests.GardenPackages();
        var manifest = PublishLifecycle(packages.Options.PackageRoot);
        var assembly = Assembly.Load(File.ReadAllBytes(Path.Combine(packages.Options.PackageRoot, "pollination", manifest.Version, manifest.Assembly)));
        using var module = (IRuntimeModule)Activator.CreateInstance(assembly.GetType(manifest.EntryType, throwOnError: true)!)!;
        manifest = manifest with { Settings = JsonSerializer.SerializeToElement(new { mothLifecycle = true, mothMaintenancePerSecond = 0.002 }) };
        var builder = new ModuleBuilder(manifest, new TypeRegistry(8), new TypeRegistry(8));
        module.Register(builder);
        var world = new RuntimeWorld { Options = new WorldOptions { TimeStep = 0.25 } };
        world.State("pollination").Version = 2;
        var moth = world.CreateEntity(new Position(20, 20));
        var data = moth.Components["pollination.moth"] = new ComponentData { Version = 2 };
        data.Write("restInSeconds", 100.0);
        module.Migrate(world, manifest);
        var tick = Assert.Single(builder.Systems).Update;
        for (int i = 0; i < 40; i++) tick(world);
        Assert.Equal(0.07, data.Read<double>("reserve"), 12);
        Assert.Equal(0.02, world.State("pollination").Read<double>("metabolicWaste"), 12);
        Assert.Single(world.Entities);
        AssertBalances(world, withSoil: false);

        var invalid = manifest with { Settings = JsonSerializer.SerializeToElement(new { mothLifecycle = true, mothMaintenancePerSecond = 0 }) };
        Assert.Throws<InvalidDataException>(() => module.Register(new ModuleBuilder(invalid, new TypeRegistry(8), new TypeRegistry(8))));
    }

    private static ModuleManifest PublishLifecycle(string root)
    {
        var catalog = new PackageCatalog(root);
        var previous = new PackageReference("pollination", "1.1.0");
        var manifest = catalog.Read(previous) with { Version = "1.2.0", Settings = JsonSerializer.SerializeToElement(new { mothLifecycle = true }) };
        string target = catalog.DirectoryFor(new("pollination", manifest.Version));
        Directory.CreateDirectory(target);
        GardenTests.GardenPackages.CopyLogic(catalog.DirectoryFor(previous), target, manifest);
        WorldCheckpoint.Atomic(Path.Combine(target, "module.json"), manifest);
        return manifest;
    }

    private static RuntimeEntity AddFlower(RuntimeWorld world, Position position, double biomass)
    {
        var flower = world.CreateEntity(position);
        flower.Components["flora.plant"] = new();
        flower.Components["pollination.bloom"] = new();
        flower.Require("flora.plant").Write("biomass", biomass);
        return flower;
    }

    private static void AssertBalances(RuntimeWorld world, bool withSoil)
    {
        var state = world.State("pollination");
        var moths = world.Entities.Where(e => e.Components.ContainsKey("pollination.moth")).Select(e => e.Require("pollination.moth")).ToArray();
        Assert.Equal(state.Read<double>("cargoInitial") + state.Read<double>("cargoCollected"),
            moths.Sum(m => m.Read<double>("cargo")) + state.Read<double>("cargoDeposited") +
            state.Read<double>("cargoConsumed") + state.Read<double>("cargoReleased"), 11);
        Assert.Equal(state.Read<double>("lifeInitialMass") + state.Read<double>("cargoConsumed"),
            moths.Sum(m => m.Read<double>("reserve") + m.Read<double>("bodyMass")) +
            state.Read<double>("metabolicWaste") + state.Read<double>("deadMothMass"), 11);
        double returned = state.Read<double>("metabolicWaste") + state.Read<double>("deadMothMass") + state.Read<double>("cargoReleased");
        if (withSoil)
        {
            var soil = world.State("soil");
            Assert.Equal(returned, soil.Read<double>("organicAdded"), 11);
            Assert.Equal(returned, soil.Read<double[]>("organic").Sum() + soil.Read<double[]>("mineral").Sum(), 11);
            Assert.Equal(0, state.Read<double>("externalizedMatter"));
        }
        else Assert.Equal(returned, state.Read<double>("externalizedMatter"), 11);
    }
}
