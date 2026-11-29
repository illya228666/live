using System.Text.Json;
using ArtificialLife.Application;
using ArtificialLife.Core;
using Xunit;

namespace ArtificialLife.Tests;

public sealed partial class GardenTests
{
    [Fact]
    public void FloraDispersalInheritsRadiusWithAnOffspringReserveTradeoff()
    {
        using var packages = CreateDispersalPackages();
        using var shortRange = OpenDispersalFixture(packages, -0.5);
        using var longRange = OpenDispersalFixture(packages, 0.5);
        var shortBirth = AdvanceDispersalBirth(shortRange);
        var longBirth = AdvanceDispersalBirth(longRange);

        Assert.Equal(shortBirth.Distance / 0.85, longBirth.Distance / 1.15, 12);
        Assert.True(longBirth.Distance > shortBirth.Distance);
        Assert.Equal(0.215, shortBirth.Reserve, 12);
        Assert.Equal(0.185, longBirth.Reserve, 12);
        Assert.Equal(1.0, longBirth.ChildTrait - shortBirth.ChildTrait, 12);
        Assert.InRange(shortBirth.ChildTrait, -0.7, -0.3);
        Assert.InRange(longBirth.ChildTrait, 0.3, 0.7);
        AssertExactContinuation(longRange);
    }

    [Fact]
    public void FloraDispersalHotUpgradeGivesLegacyPlantsANeutralTrait()
    {
        using var packages = CreateDispersalPackages();
        using var world = OpenDispersalFixture(packages);
        var existing = Assert.Single(world.Snapshot().Entities, entity => entity.Components.ContainsKey("flora.plant"));
        var data = existing.Components["flora.plant"];
        Assert.True(data.Values.ContainsKey("dispersalTrait"));
        Assert.Equal(0, data.Read<double>("dispersalTrait"));
        Assert.Equal(1, data.Read<double>("biomass"));
        Assert.Equal(0, world.CaptureMetrics()["flora:dispersalBirths"]);

        var birth = AdvanceDispersalBirth(world);
        Assert.InRange(birth.Distance, 6, 14);
        Assert.Equal(0.2, birth.Reserve, 12);
        Assert.InRange(birth.ChildTrait, -0.2, 0.2);
        Assert.NotEqual(0, birth.ChildTrait);
    }

    [Fact]
    public void FloraDispersalUsesSpatialLimitsWhileKeepingAnExplicitPopulationCap()
    {
        using var spatial = CreateDispersalPackages();
        using var capped = CreateDispersalPackages(new { heritableDispersal = true, maximumPlants = 48 });
        using var unbounded = OpenDispersalFixture(spatial, fillLegacyCap: true);
        using var bounded = OpenDispersalFixture(capped, fillLegacyCap: true);
        unbounded.AdvanceWorld();
        bounded.AdvanceWorld();
        Assert.Equal(49, unbounded.CaptureMetrics()["flora:plants"]);
        Assert.Equal(1, unbounded.CaptureMetrics()["flora:dispersalBirths"]);
        Assert.Equal(48, bounded.CaptureMetrics()["flora:plants"]);
        Assert.Equal(0, bounded.CaptureMetrics()["flora:dispersalBirths"]);
    }

    [Fact]
    public void FloraDispersalPreservesTheOldExplicitCapThroughUpgradeAndRestore()
    {
        using var packages = CreateDispersalPackages();
        using var legacy = OpenLegacyDispersalFixture(packages, fillLegacyCap: true, legacyMaximumPlants: 48);
        string checkpoint = Path.Combine(Path.GetTempPath(), "live-dispersal-legacy-" + Guid.NewGuid().ToString("N"));
        try
        {
            string generation = WorldCheckpoint.Save(checkpoint, legacy);
            new RuntimePackageImporter(Path.Combine(generation, "packages")).Import([
                Path.Combine(packages.Options.PackageRoot, "flora", FloraVersion)
            ]);
            using var world = WorldCheckpoint.Open(checkpoint);
            var upgrade = world.Activate(new("dispersal", [new("flora", FloraVersion)]));
            Assert.True(upgrade.Accepted, upgrade.Message);
            world.AdvanceWorld();
            Assert.Equal(48, world.CaptureMetrics()["flora:plants"]);
            Assert.Equal(0, world.CaptureMetrics()["flora:dispersalBirths"]);
            Assert.DoesNotContain(world.Packages.Single(package => package.Id == "flora").Settings.EnumerateObject(),
                setting => setting.Name == "maximumPlants");
            Assert.Equal(48, world.Snapshot().ModuleState["flora"].Read<int>("dispersalMaximumPlants"));
            AssertExactContinuation(world);
            Assert.Equal(0, world.CaptureMetrics()["flora:dispersalBirths"]);
        }
        finally { Directory.Delete(checkpoint, true); }
    }

    [Fact]
    public void FloraDispersalEnforcesMinimumSpacingBetweenSeedlingsInTheSameTick()
    {
        using var packages = CreateDispersalPackages();
        using var world = OpenDispersalFixture(packages, overlappingProposals: true);
        world.AdvanceWorld();
        Assert.Equal(1, world.CaptureMetrics()["flora:dispersalBirths"]);
        Assert.Equal(3, world.CaptureMetrics()["flora:plants"]);
    }

    [Fact]
    public void FloraDispersalPreservesInheritanceWhenSoilIsActivated()
    {
        using var packages = CreateDispersalPackages();
        using var world = OpenDispersalFixture(packages, 0.5);
        AdvanceDispersalBirth(world);
        var before = world.Snapshot();
        var beforeMetrics = world.CaptureMetrics().Where(metric => metric.Key.StartsWith("flora:", StringComparison.Ordinal)).ToArray();

        var upgrade = world.Activate(new("soil", [new("soil", "1.0.0")]));
        Assert.True(upgrade.Accepted, upgrade.Message);
        var after = world.Snapshot();
        Assert.Equal(before.Age, after.Age);
        foreach (string key in new[] { "flora", "rng:flora", "rng:flora.dispersal" })
            Assert.Equal(JsonSerializer.Serialize(before.ModuleState[key]), JsonSerializer.Serialize(after.ModuleState[key]));
        foreach (var plant in before.Entities.Where(entity => entity.Components.ContainsKey("flora.plant")))
        {
            var retained = Assert.Single(after.Entities, entity => entity.Id == plant.Id);
            Assert.Equal(JsonSerializer.Serialize(plant.Components["flora.plant"]), JsonSerializer.Serialize(retained.Components["flora.plant"]));
            Assert.True(retained.Components.ContainsKey("soil.root"));
        }
        Assert.Equal(beforeMetrics, world.CaptureMetrics().Where(metric => metric.Key.StartsWith("flora:", StringComparison.Ordinal)));
        AssertExactContinuation(world);
    }

    private static GardenPackages CreateDispersalPackages(object? settings = null) => new(floraSettings: settings ?? new { heritableDispersal = true },
        legacyFloraType: typeof(DispersalParentFixture));

    private static RuntimeSession OpenDispersalFixture(GardenPackages packages, double? parentTrait = null,
        bool fillLegacyCap = false, bool overlappingProposals = false)
    {
        var world = OpenLegacyDispersalFixture(packages, parentTrait, fillLegacyCap, overlappingProposals);
        try
        {
            var upgrade = world.Activate(new("dispersal", [new("flora", FloraVersion)]));
            Assert.True(upgrade.Accepted, upgrade.Message);
            return world;
        }
        catch { world.Dispose(); throw; }
    }

    private static RuntimeSession OpenLegacyDispersalFixture(GardenPackages packages, double? parentTrait = null,
        bool fillLegacyCap = false, bool overlappingProposals = false, int? legacyMaximumPlants = null)
    {
        var legacySettings = new Dictionary<string, object?>
        {
            ["dispersalTrait"] = parentTrait,
            ["fillLegacyCap"] = fillLegacyCap,
            ["overlappingProposals"] = overlappingProposals
        };
        if (legacyMaximumPlants.HasValue) legacySettings.Add("maximumPlants", legacyMaximumPlants.Value);
        var options = packages.Options with
        {
            Settings = new() { ["flora"] = JsonSerializer.SerializeToElement(legacySettings) }
        };
        var world = new RuntimeSession(options);
        try
        {
            var installed = world.Activate(new("legacy", [new("flora", "1.0.0")]));
            Assert.True(installed.Accepted, installed.Message);
            return world;
        }
        catch { world.Dispose(); throw; }
    }

    private static (double Distance, double Reserve, double ChildTrait) AdvanceDispersalBirth(RuntimeSession session)
    {
        var parent = Assert.Single(session.Snapshot().Entities, entity => entity.Components.ContainsKey("flora.plant"));
        session.AdvanceWorld();
        var plants = session.Snapshot().Entities.Where(entity => entity.Components.ContainsKey("flora.plant")).ToArray();
        var child = Assert.Single(plants, entity => entity.Id != parent.Id);
        double reserve = child.Components["flora.plant"].Read<double>("biomass");
        double childTrait = child.Components["flora.plant"].Read<double>("dispersalTrait");
        double distance = parent.Position.DistanceTo(child.Position);
        Assert.Equal(0.76, plants.Single(entity => entity.Id == parent.Id).Components["flora.plant"].Read<double>("biomass"), 12);
        var metrics = session.CaptureMetrics();
        Assert.Equal(1, metrics["flora:dispersalBirths"]);
        Assert.Equal(1, metrics["flora:seedlings"]);
        Assert.Equal(0, metrics["flora:foodSpawned"]);
        Assert.Equal(distance, metrics["flora:dispersalDistance"], 12);
        Assert.Equal(reserve, metrics["flora:dispersalReserve"], 12);
        double parentTrait = parent.Components["flora.plant"].Read<double>("dispersalTrait");
        Assert.Equal(parentTrait, metrics["flora:dispersalParentTrait"], 12);
        Assert.Equal(parentTrait * distance, metrics["flora:dispersalParentTraitDistance"], 12);
        return (distance, reserve, childTrait);
    }
}

public sealed class DispersalParentFixture : IRuntimeModule
{
    private double parentTrait;
    private bool fillLegacyCap, overlappingProposals;

    public void Register(ModuleBuilder builder)
    {
        parentTrait = builder.Manifest.Settings.TryGetProperty("dispersalTrait", out var trait) && trait.ValueKind == JsonValueKind.Number
            ? trait.GetDouble() : 2;
        fillLegacyCap = builder.Settings.Boolean("fillLegacyCap");
        overlappingProposals = builder.Settings.Boolean("overlappingProposals");
        builder.Components.Add(new("flora.plant", 1, (_, _) => false, (_, _, _) => { }));
    }

    public void Migrate(RuntimeWorld world, ModuleManifest? previous)
    {
        var first = new Position(40, 40);
        var original = CreatePlant(world, first, 1.0, 0.0);
        if (parentTrait <= 1) original.Write("dispersalTrait", parentTrait);
        if (fillLegacyCap)
            for (int i = 0; i < 47; i++) CreatePlant(world, new Position(85, 85), 0.5, 24);
        if (overlappingProposals)
        {
            var preview = world.Copy();
            var firstOffset = SampleOffset(preview);
            var secondOffset = SampleOffset(preview);
            CreatePlant(world, new Position(first.X + firstOffset.X - secondOffset.X, first.Y + firstOffset.Y - secondOffset.Y), 1, 0);
        }
    }

    private static ComponentData CreatePlant(RuntimeWorld world, Position position, double biomass, double seedInSeconds)
    {
        var plant = world.CreateEntity(position);
        plant.Components["food.apple"] = new();
        var data = plant.Components["flora.plant"] = new();
        data.Write("biomass", biomass);
        data.Write("seedInSeconds", seedInSeconds);
        return data;
    }

    private static Position SampleOffset(RuntimeWorld world)
    {
        double angle = world.Random("flora") * Math.Tau;
        double distance = 6 + world.Random("flora") * 8;
        return new Position(Math.Cos(angle) * distance, Math.Sin(angle) * distance);
    }
}
