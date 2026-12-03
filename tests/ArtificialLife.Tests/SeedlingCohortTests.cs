using System.Security.Cryptography;
using System.Text.Json;
using ArtificialLife.Application;
using ArtificialLife.Core;
using Xunit;

namespace ArtificialLife.Tests;

public sealed class SeedlingCohortTests
{
    private const string Id = "seedling-cohorts";
    private static readonly PackageReference Cohort = new(Id, "1.0.0");

    [Fact]
    public void HotInstallAfterLegacyRestoreCountsOnlyNewColoniesAndWaitsForTheirOwnWindows()
    {
        using var packages = new GardenTests.GardenPackages(legacyFloraType: typeof(CohortFloraFixture));
        using var legacy = new RuntimeSession(packages.Options);
        Assert.True(legacy.Activate(new("flora", [new("flora", "1.0.0")])).Accepted);
        while (legacy.Age < 10) legacy.AdvanceWorld();

        string checkpoint = Path.Combine(packages.Options.PackageRoot, "legacy-checkpoint");
        string generation = WorldCheckpoint.Save(checkpoint, legacy);
        InstallPackage(Path.Combine(generation, "packages"));
        using var world = WorldCheckpoint.Open(checkpoint);
        var activation = world.Activate(new("cohorts", [Cohort]));
        Assert.True(activation.Accepted, activation.Message);
        Assert.Equal(legacy.Age, world.Age);
        Assert.Equal(JsonSerializer.Serialize(legacy.Snapshot().Entities), JsonSerializer.Serialize(world.Snapshot().Entities));
        AssertCounts(world, completed: 0, survived: 0, pending: 0);

        world.AdvanceWorld();
        AssertCounts(world, completed: 0, survived: 0, pending: 3);
        Assert.DoesNotContain(world.Snapshot().Entities, entity => entity.Position.X == 22);
        while (world.Age < 100) world.AdvanceWorld();
        string midWindow = WorldCheckpoint.Save(Path.Combine(packages.Options.PackageRoot, "mid-window"), world);
        using var restored = WorldCheckpoint.Open(midWindow);
        Assert.Equal(world.Snapshot(), restored.Snapshot());
        while (world.Age < 210)
        {
            world.AdvanceWorld();
            restored.AdvanceWorld();
            Assert.Equal(world.Snapshot(), restored.Snapshot());
        }
        AssertCounts(world, completed: 0, survived: 0, pending: 4);

        world.AdvanceWorld();
        restored.AdvanceWorld();
        Assert.Equal(world.Snapshot(), restored.Snapshot());
        AssertCounts(world, completed: 3, survived: 1, pending: 1);
        var metrics = world.CaptureMetrics();
        Assert.Equal(2, metrics[Id + ":completed_below0_2"]);
        Assert.Equal(0, metrics[Id + ":survived_below0_2"]);
        Assert.Equal(1, metrics[Id + ":completed_atLeast0_2"]);
        Assert.Equal(1, metrics[Id + ":survived_atLeast0_2"]);
        Assert.Equal(0, metrics[Id + ":completed_unknownMass"]);

        world.AdvanceWorld();
        restored.AdvanceWorld();
        Assert.Equal(world.Snapshot(), restored.Snapshot());
        AssertCounts(world, completed: 4, survived: 2, pending: 0);
        Assert.Equal(1, world.CaptureMetrics()[Id + ":survived_unknownMass"]);
        Assert.Equal(0, world.CaptureMetrics()[Id + ":untrackedNewColonies"]);
        Assert.DoesNotContain(world.Snapshot().ModuleState[Id].Values.Keys, key => key.StartsWith("pending:", StringComparison.Ordinal));

        // Add another colony after completed entries were removed, immediately after a new checkpoint.
        // The uninterrupted and restored states must serialize identically, not just contain equal values.
        string afterWindows = WorldCheckpoint.Save(Path.Combine(packages.Options.PackageRoot, "after-windows"), world);
        using var compactedRestore = WorldCheckpoint.Open(afterWindows);
        world.AdvanceWorld();
        compactedRestore.AdvanceWorld();
        AssertCounts(world, completed: 4, survived: 2, pending: 1);
        Assert.Equal(world.Snapshot(), compactedRestore.Snapshot());
    }

    [Fact]
    public void ShippedFloraEnrollsOffspringAndFoodSpawnsWithoutChangingPhysicalState()
    {
        using var packages = new GardenTests.GardenPackages(floraSettings: new { heritableDispersal = true },
            legacyFloraType: typeof(DispersalParentFixture));
        InstallPackage(packages.Options.PackageRoot);
        using var observed = new RuntimeSession(packages.Options);
        using var control = new RuntimeSession(packages.Options);
        foreach (var world in new[] { observed, control })
            Assert.True(world.Activate(new("legacy-flora", [new("flora", "1.0.0")])).Accepted);
        Assert.True(control.Activate(new("flora", [new("flora", GardenTests.FloraVersion)])).Accepted);
        var activation = observed.Activate(new("flora-and-cohorts", [new("flora", GardenTests.FloraVersion), Cohort]));
        Assert.True(activation.Accepted, activation.Message);

        while (observed.Age < 201) { observed.AdvanceWorld(); control.AdvanceWorld(); }
        Assert.Equal(1, observed.CaptureMetrics()["flora:seedlings"]);
        Assert.Equal(1, observed.CaptureMetrics()["flora:foodSpawned"]);
        AssertCounts(observed, completed: 1, survived: 1, pending: 1);
        Assert.Equal(1, observed.CaptureMetrics()[Id + ":survived_atLeast0_2"]);
        Assert.Equal(JsonSerializer.Serialize(control.Snapshot().Entities), JsonSerializer.Serialize(observed.Snapshot().Entities));
        foreach (var (key, state) in control.Snapshot().ModuleState)
            Assert.Equal(JsonSerializer.Serialize(state), JsonSerializer.Serialize(observed.Snapshot().ModuleState[key]));
    }

    [Fact]
    public void ExcessBirthsAreReportedSeparatelyFromCompletedWindows()
    {
        using var packages = new GardenTests.GardenPackages(legacyFloraType: typeof(CohortFloraFixture));
        InstallPackage(packages.Options.PackageRoot);
        using var world = new RuntimeSession(packages.Options with
        {
            Settings = new() { ["flora"] = JsonSerializer.SerializeToElement(new { burst = true }) }
        });
        Assert.True(world.Activate(new("flora-and-cohorts", [new("flora", "1.0.0"), Cohort])).Accepted);

        while (world.Age < 11) world.AdvanceWorld();
        AssertCounts(world, completed: 0, survived: 0, pending: 4096);
        Assert.Equal(1, world.CaptureMetrics()[Id + ":untrackedNewColonies"]);

        while (world.Age < 211) world.AdvanceWorld();
        AssertCounts(world, completed: 4096, survived: 0, pending: 0);
        Assert.Equal(1, world.CaptureMetrics()[Id + ":untrackedNewColonies"]);
    }

    private static void AssertCounts(RuntimeSession world, int completed, int survived, int pending)
    {
        var metrics = world.CaptureMetrics();
        Assert.Equal(completed, metrics[Id + ":newColoniesCompleted"]);
        Assert.Equal(survived, metrics[Id + ":newColoniesSurvived"]);
        Assert.Equal(pending, metrics[Id + ":pending"]);
    }

    private static void InstallPackage(string root)
    {
        const string assembly = "ArtificialLife.Modules.SeedlingCohorts";
        string source = Path.Combine(RuntimeDefaults.RepositoryRoot(), "src", assembly);
        string binary = Path.Combine(source, "bin", "Release", "net10.0", assembly + ".dll");
        string destination = Path.Combine(root, Cohort.Id, Cohort.Version);
        Directory.CreateDirectory(destination);
        File.Copy(binary, Path.Combine(destination, Path.GetFileName(binary)));
        using var description = JsonDocument.Parse(File.ReadAllText(Path.Combine(source, "package.json")));
        var manifest = description.RootElement.GetProperty("packages")[0].GetProperty("manifest")
            .Deserialize<ModuleManifest>(PackageCatalog.Json)!;
        WorldCheckpoint.Atomic(Path.Combine(destination, "module.json"), manifest with
        {
            Assembly = Path.GetFileName(binary),
            LogicHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(binary)))
        });
    }
}

public sealed class CohortFloraFixture : IRuntimeModule
{
    private const string Plant = "flora.plant";

    public void Register(ModuleBuilder builder)
    {
        bool burst = builder.Settings.Boolean("burst");
        builder.Components.Add(new(Plant, 1, (_, _) => false, (_, _, _) => { }));
        builder.Systems.Add(new("flora.grow", world =>
        {
            if (burst)
            {
                if (world.Age == 11)
                    for (int i = 0; i < 4097; i++) Add(world, 22, 0.15);
                return;
            }
            if (world.Age == 11)
            {
                Add(world, 20, 0.1);
                Add(world, 21, 0.2);
                Add(world, 22, 0.15);
            }
            if (world.Age == 12) Add(world, 23, null);
            if (world.Age == 213) Add(world, 24, 0.3);
            if (world.Age == 211) world.Entities.RemoveAll(entity => entity.Position.X == 20);
        }, ["food.spawn"]));
        builder.Systems.Add(new("flora.test-exhaustion", world =>
        {
            if (world.Age == 11) world.Entities.RemoveAll(entity => entity.Position.X == 22);
            if (!burst && world.Age == 12) world.Entities.Single(entity => entity.Position.X == 21).Require(Plant).Write("biomass", 0.05);
        }, ["flora.grow"]));
    }

    public void Migrate(RuntimeWorld world, ModuleManifest? previous) => Add(world, 19, 0.5);

    private static void Add(RuntimeWorld world, int x, double? biomass)
    {
        var colony = world.CreateEntity(new(x, 20));
        var plant = colony.Components[Plant] = new();
        if (biomass is double mass) plant.Write("biomass", mass);
    }
}
