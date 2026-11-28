using ArtificialLife.Application;
using ArtificialLife.Core;
using Xunit;

namespace ArtificialLife.Tests;

public sealed class SoilCycleTests
{
    [Fact]
    public void SoilMigratesEmptyThenConservesMassAndFeedsOnlyLocalRoots()
    {
        using var packages = new GardenTests.GardenPackages(floraSettings: new { maximumPlants = 2 });
        using var original = new RuntimeSession(packages.Options);
        var installed = original.Activate(new("legacy-flora", [new("flora", "1.0.0")]));
        Assert.True(installed.Accepted, installed.Message);
        var incompatible = original.Activate(new("soil-without-exchange", [new("soil", "1.0.0")]));
        Assert.False(incompatible.Accepted);
        Assert.Contains("Missing capability", incompatible.Message);
        string checkpoint = Path.Combine(Path.GetTempPath(), "live-soil-legacy-" + Guid.NewGuid().ToString("N"));
        try
        {
            var previous = original.Snapshot();
            var dying = previous.Entities.Single(e => e.Components.ContainsKey("flora.plant") &&
                e.Components["flora.plant"].Read<double>("biomass") == 0.0002);
            var hot = previous.Entities.Single(e => e.Position == new Position(55, 50));
            var cool = previous.Entities.Single(e => e.Position == new Position(25, 25));
            double dt = packages.Options.World.TimeStep;

            string generation = WorldCheckpoint.Save(checkpoint, original);
            var importer = new RuntimePackageImporter(Path.Combine(generation, "packages"));
            importer.Import([
                Path.Combine(packages.Options.PackageRoot, "flora", GardenTests.FloraVersion),
                Path.Combine(packages.Options.PackageRoot, "soil", "1.0.0")
            ]);
            using var world = WorldCheckpoint.Open(checkpoint);
            var upgraded = world.Activate(new("cycle", [new("flora", GardenTests.FloraVersion), new("soil", "1.0.0")]));
            Assert.True(upgraded.Accepted, upgraded.Message);
            var afterActivation = world.Snapshot();
            Assert.Equal(previous.Age, afterActivation.Age);
            foreach (var plant in new[] { dying, hot, cool })
            {
                var retained = afterActivation.Entities.Single(e => e.Id == plant.Id);
                Assert.Equal(plant.Position, retained.Position);
                Assert.Equal(plant.Components["flora.plant"].Read<double>("biomass"), retained.Components["flora.plant"].Read<double>("biomass"));
                Assert.Equal(0, retained.Components["soil.root"].Read<double>("uptakePerSecond"));
            }
            Assert.Equal(0, world.CaptureMetrics()["soil:organicStock"]);

            world.AdvanceWorld();
            var first = world.Snapshot();
            Assert.DoesNotContain(first.Entities, e => e.Id == dying.Id);
            int neighbors = new[] { hot, cool }.Count(e => e.Position.DistanceTo(dying.Position) < 7);
            double exposedMass = 0.0002 + 0.018 * 0.05 / (1 + neighbors * 0.3) * dt;
            var metrics = world.CaptureMetrics();
            Assert.Equal(2 * 0.006 * dt + exposedMass, metrics["soil:organicAdded"], 12);
            Assert.Equal(0, metrics["soil:rootUptake"]);
            int vacantCell = (int)(dying.Position.Y / first.Height * 16) * 16 + (int)(dying.Position.X / first.Width * 16);
            Assert.Equal(exposedMass, first.ModuleState["soil"].Read<double[]>("organic")[vacantCell] +
                first.ModuleState["soil"].Read<double[]>("mineral")[vacantCell], 12);

            world.AdvanceWorld();
            var second = world.Snapshot();
            var hotNow = second.Entities.Single(e => e.Id == hot.Id);
            double uptake = hotNow.Components["soil.root"].Read<double>("uptakePerSecond");
            Assert.InRange(uptake, double.Epsilon, 0.003);
            Assert.Equal(0, second.Entities.Single(e => e.Id == cool.Id).Components["soil.root"].Read<double>("uptakePerSecond"));
            var hotBefore = first.Entities.Single(e => e.Id == hot.Id).Components["flora.plant"];
            var hotAfter = hotNow.Components["flora.plant"];
            double expected = hotBefore.Read<double>("biomass") + (0.018 * hotAfter.Read<double>("suitability") - 0.006 + uptake) * dt;
            Assert.Equal(expected, hotAfter.Read<double>("biomass"), 12);

            for (int i = 0; i < 150; i++) world.AdvanceWorld();
            var later = world.Snapshot().ModuleState["soil"];
            metrics = world.CaptureMetrics();
            Assert.True(later.Read<double[]>("mineral")[vacantCell] > first.ModuleState["soil"].Read<double[]>("mineral")[vacantCell]);
            Assert.Equal(exposedMass, later.Read<double[]>("organic")[vacantCell] + later.Read<double[]>("mineral")[vacantCell], 12);
            Assert.Equal(metrics["soil:organicAdded"], metrics["soil:organicStock"] + metrics["soil:mineralStock"] + metrics["soil:rootUptake"], 12);
            Assert.Equal(metrics["soil:mineralized"], metrics["soil:mineralStock"] + metrics["soil:rootUptake"], 12);
            Assert.True(metrics["soil:rootUptake"] > 0);
            GardenTests.AssertExactContinuation(world);
        }
        finally { Directory.Delete(checkpoint, true); }
    }
}
