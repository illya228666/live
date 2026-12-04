using System.Reflection;
using System.Text.Json;
using ArtificialLife.Application;
using ArtificialLife.Core;
using Xunit;

namespace ArtificialLife.Tests;

public sealed class SoilMineralExchangeTests
{
    [Theory]
    [InlineData(null, 1)]
    [InlineData(0.0, 1)]
    [InlineData(0.012, 1)]
    [InlineData(0.012, 1_000_000)]
    public void StockFlowsToOrthogonalNeighborsFromOneSnapshotAndWrapsBothAxes(double? rate, double timeStep)
    {
        using var packages = new GardenTests.GardenPackages();
        var manifest = PublishCandidate(packages.Options.PackageRoot, rate);
        string binary = Path.Combine(packages.Options.PackageRoot, "soil", manifest.Version, manifest.Assembly);
        var type = Assembly.Load(File.ReadAllBytes(binary)).GetType(manifest.EntryType, throwOnError: true)!;
        using var module = (IRuntimeModule)Activator.CreateInstance(type)!;
        var builder = new ModuleBuilder(manifest, new TypeRegistry(8), new TypeRegistry(8));
        module.Register(builder);
        var world = new RuntimeWorld { Options = new WorldOptions { TimeStep = timeStep } };
        module.Migrate(world, previous: null);
        var state = world.State("soil");
        double[] stock = state.Read<double[]>("mineral");
        const int center = 8 * 16 + 8;
        const int corner = 15 * 16 + 15;
        stock[corner] = 4;
        stock[0] = 8;
        stock[center] = 8;
        var organic = state.Read<double[]>("organic");
        organic[center] = 2;
        state.Write("organic", organic);
        state.Write("mineral", stock);
        state.Write("mineralized", 23.0);
        state.Write("mineralExported", 3.0); // Losses recorded before the upgrade.
        state.Write("organicAdded", 25.0);

        Assert.Single(builder.Systems).Update(world);
        var next = state.Read<double[]>("mineral");
        double converted = 2 * (1 - Math.Exp(-0.015 * timeStep));
        double weight = (1 - Math.Exp(-2 * (rate ?? 0) * timeStep)) / 8;
        double cornerShare = 8 * weight;
        double centerShare = (8 + converted) * weight;
        Assert.Equal(2 - converted, state.Read<double[]>("organic")[center], 12);
        Assert.Equal(23 + converted, state.Read<double>("mineralized"), 12);
        Assert.Equal(8 - 4 * cornerShare, next[0], 12);
        Assert.Equal(8 + converted - 4 * centerShare, next[center], 12);
        Assert.Equal(4 - 2 * cornerShare, next[corner], 12);
        Assert.Equal(cornerShare, next[1], 12);
        Assert.Equal(1.5 * cornerShare, next[15], 12);
        Assert.Equal(1.5 * cornerShare, next[15 * 16], 12);
        Assert.Equal(0.5 * cornerShare, next[corner - 1], 12);
        Assert.Equal(0.5 * cornerShare, next[corner - 16], 12);
        Assert.Equal(cornerShare, next[16], 12);
        foreach (int cell in new[] { center - 1, center + 1, center - 16, center + 16 })
            Assert.Equal(centerShare, next[cell], 12);
        Assert.Equal(0, next[2]);
        Assert.Equal(0, next[17]);
        Assert.Equal(3, state.Read<double>("mineralExported"), 12);
        Assert.Equal(6 * cornerShare + 4 * centerShare, state.Read<double>("mineralTransferred"), 12);
        Assert.All(next, mass => Assert.True(mass >= 0));
        Assert.Equal(23 + converted, next.Sum() + state.Read<double>("mineralExported"), 12);
    }

    [Fact]
    public void SoilUpgradePreservesOldStocksAndContinuesWithoutLosingMinerals()
    {
        using var packages = new GardenTests.GardenPackages();
        var options = packages.Options;
        var candidate = PublishCandidate(options.PackageRoot, 0.012);
        using var legacy = new RuntimeSession(options);
        var installed = legacy.Activate(new("closed", [new("flora", GardenTests.FloraVersion), new("soil", "1.0.0")]));
        Assert.True(installed.Accepted, installed.Message);
        for (int i = 0; i < 1000; i++) legacy.AdvanceWorld();
        var before = legacy.Snapshot();
        Assert.True(legacy.CaptureMetrics()["soil:mineralStock"] > 0);

        string checkpoint = Path.Combine(Path.GetTempPath(), "live-soil-wrap-" + Guid.NewGuid().ToString("N"));
        try
        {
            string generation = WorldCheckpoint.Save(checkpoint, legacy);
            new RuntimePackageImporter(Path.Combine(generation, "packages")).Import([
                Path.Combine(options.PackageRoot, "soil", candidate.Version)
            ]);
            using var world = WorldCheckpoint.Open(checkpoint);
            var upgraded = world.Activate(new("periodic", [new("soil", candidate.Version)]));
            Assert.True(upgraded.Accepted, upgraded.Message);
            var after = world.Snapshot();
            Assert.Equal(before.Age, after.Age);
            Assert.Equal(JsonSerializer.Serialize(before.Entities), JsonSerializer.Serialize(after.Entities));
            Assert.Equal(JsonSerializer.Serialize(before.ModuleState["soil"]), JsonSerializer.Serialize(after.ModuleState["soil"]));
            Assert.Equal(0, world.CaptureMetrics()["soil:mineralExported"]);
            for (int i = 0; i < 200; i++) world.AdvanceWorld();

            var metrics = world.CaptureMetrics();
            Assert.True(metrics["soil:mineralTransferred"] > 0);
            Assert.Equal(0, metrics["soil:mineralExported"]);
            Assert.Equal(metrics["soil:mineralized"], metrics["soil:mineralStock"] + metrics["soil:mineralExported"] + metrics["soil:rootUptake"], 10);
            Assert.Equal(metrics["soil:organicAdded"], metrics["soil:organicStock"] + metrics["soil:mineralized"], 10);
            GardenTests.AssertExactContinuation(world);
        }
        finally { Directory.Delete(checkpoint, true); }
    }

    private static ModuleManifest PublishCandidate(string root, double? exchangeRate)
    {
        var catalog = new PackageCatalog(root);
        var previous = new PackageReference("soil", "1.0.0");
        var manifest = catalog.Read(previous) with
        {
            Version = "1.1.0",
            Settings = exchangeRate is null
                ? JsonSerializer.SerializeToElement(new { })
                : JsonSerializer.SerializeToElement(new { mineralExchangePerSecond = exchangeRate })
        };
        string target = catalog.DirectoryFor(new("soil", manifest.Version));
        Directory.CreateDirectory(target);
        GardenTests.GardenPackages.CopyLogic(catalog.DirectoryFor(previous), target, manifest);
        WorldCheckpoint.Atomic(Path.Combine(target, "module.json"), manifest);
        return manifest;
    }
}
