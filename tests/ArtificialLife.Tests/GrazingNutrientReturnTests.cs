using System.Reflection;
using System.Text.Json;
using ArtificialLife.Application;
using ArtificialLife.Core;
using Xunit;

namespace ArtificialLife.Tests;

public sealed class GrazingNutrientReturnTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ActualBiteFillsTheBoundedReserveAndReleasesAtTheAnimalsNewCell(bool hasSoil)
    {
        using var packages = new GardenTests.GardenPackages();
        var catalog = new PackageCatalog(packages.Options.PackageRoot);
        var reference = new PackageReference("grazing", "1.0.0");
        var manifest = catalog.Read(reference) with
        {
            Settings = JsonSerializer.SerializeToElement(new { nutrientReturnFraction = 0.5 })
        };
        var type = Assembly.Load(File.ReadAllBytes(Path.Combine(catalog.DirectoryFor(reference), manifest.Assembly)))
            .GetType(manifest.EntryType, throwOnError: true)!;
        using var module = (IRuntimeModule)Activator.CreateInstance(type)!;
        var builder = new ModuleBuilder(manifest, new TypeRegistry(8), new TypeRegistry(8));
        module.Register(builder);
        var update = Assert.Single(builder.Systems).Update;
        var world = new RuntimeWorld { Options = new WorldOptions { Width = 160, Height = 160, TimeStep = 1 } };
        module.Migrate(world, previous: null);
        var animal = world.CreateEntity(new(5, 5));
        animal.Components.Add("wildlife.boar", new());
        var animalState = new ComponentData();
        animalState.Write("hunger", 0.6);
        animal.Components.Add("grazing.animal", animalState);
        var food = world.CreateEntity(new(5, 5));
        var plant = new ComponentData();
        plant.Write("biomass", 0.45);
        food.Components.Add("flora.plant", plant);
        food.Components.Add("grazing.scar", new());
        if (hasSoil)
        {
            world.State("soil").Write("organic", new double[256]);
            world.State("soil").Write("mineral", new double[256]);
        }

        update(world);
        var ledger = world.State("grazing");
        Assert.Equal(0.12, plant.Read<double>("biomass"));
        Assert.Equal(0.33, ledger.Read<double>("consumedMass"), 12);
        Assert.Equal(0.165, animalState.Read<double>("reserveMass"), 12);
        Assert.Equal(0, ledger.Read<double>("returnedMass"));

        animal.Position = new(25, 35);
        update(world);
        double release = 0.165 * (1 - Math.Pow(0.5, 1.0 / 20));
        Assert.Equal(0.165 - release, animalState.Read<double>("reserveMass"), 12);
        Assert.Equal(hasSoil ? release : 0, ledger.Read<double>("returnedMass"), 12);
        Assert.Equal(hasSoil ? release : 0, animalState.Read<double>("soilReturnPerSecond"), 12);
        Assert.Equal(hasSoil ? 0.165 : 0.165 + release, ledger.Read<double>("externalizedMass"), 12);
        if (hasSoil)
        {
            var organic = world.State("soil").Read<double[]>("organic");
            Assert.Equal(0, organic[0]);
            Assert.Equal(release, organic[3 * 16 + 2], 12);
            Assert.Equal(organic.Sum(), ledger.Read<double>("returnedMass"), 12);
        }
        else Assert.False(world.ModuleState.ContainsKey("soil"));

        animal.Position = food.Position;
        for (int i = 0; i < 4; i++)
        {
            animalState.Write("hunger", 1.0);
            animalState.Write("biteInSeconds", 0.0);
            plant.Write("biomass", 1.0);
            update(world);
        }
        Assert.Equal(0.6, animalState.Read<double>("reserveMass"), 12);
        Assert.Equal(ledger.Read<double>("consumedMass"), animalState.Read<double>("reserveMass") +
            ledger.Read<double>("returnedMass") + ledger.Read<double>("externalizedMass"), 12);
    }

    [Fact]
    public void WorldOnlyUpgradeKeepsExistingAnimalsAndRestoresTheMassLedgerExactly()
    {
        using var packages = new GardenTests.GardenPackages();
        var catalog = new PackageCatalog(packages.Options.PackageRoot);
        var legacy = new PackageReference("grazing", "1.0.0");
        var candidate = new PackageReference("grazing", "1.1.0");
        var manifest = catalog.Read(legacy) with
        {
            Version = candidate.Version,
            Settings = JsonSerializer.SerializeToElement(new { nutrientReturnFraction = 0.5 })
        };
        string target = catalog.DirectoryFor(candidate);
        Directory.CreateDirectory(target);
        File.Copy(Path.Combine(catalog.DirectoryFor(legacy), manifest.Assembly), Path.Combine(target, manifest.Assembly));
        WorldCheckpoint.Atomic(Path.Combine(target, "module.json"), manifest);
        using var original = new RuntimeSession(packages.Options);
        Assert.True(original.Activate(new("legacy", [new("flora", GardenTests.FloraVersion), legacy, new("soil", "1.0.0")])).Accepted);
        var before = original.Snapshot();
        string checkpoint = Path.Combine(Path.GetTempPath(), "live-grazing-" + Guid.NewGuid().ToString("N"));
        try
        {
            string generation = WorldCheckpoint.Save(checkpoint, original);
            new RuntimePackageImporter(Path.Combine(generation, "packages")).Import([target]);
            using var world = WorldCheckpoint.Open(checkpoint);
            var outcome = world.Activate(new("upgrade", [candidate]));
            Assert.True(outcome.Accepted, outcome.Message);
            Assert.Equal(before.Age, world.Age);
            Assert.Equal(JsonSerializer.Serialize(before.Entities), JsonSerializer.Serialize(world.Snapshot().Entities));
            Assert.Equal(0, world.CaptureMetrics()["grazing:reserveMass"]);
            for (int i = 0; i < 4000; i++) world.AdvanceWorld();
            var metrics = world.CaptureMetrics();
            Assert.True(metrics["grazing:returnedMass"] > 0);
            Assert.Equal(metrics["grazing:consumedMass"], metrics["grazing:reserveMass"] +
                metrics["grazing:returnedMass"] + metrics["grazing:externalizedMass"], 10);
            GardenTests.AssertExactContinuation(world);
        }
        finally { Directory.Delete(checkpoint, true); }
    }
}
