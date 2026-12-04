using System.Reflection;
using System.Text.Json;
using ArtificialLife.Application;
using ArtificialLife.Core;
using Xunit;

namespace ArtificialLife.Tests;

public sealed class FloraHabitatTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SeparatesOccupiedSitesFromVacantAndHeatBlockedSites(bool hot)
    {
        using var packages = new GardenTests.GardenPackages();
        var catalog = new PackageCatalog(packages.Options.PackageRoot);
        var package = new PackageReference("flora", GardenTests.FloraVersion);
        var manifest = catalog.Read(package) with
        {
            Settings = JsonSerializer.SerializeToElement(new { habitatDiagnostics = true }),
        };
        var assembly = Assembly.Load(File.ReadAllBytes(Path.Combine(catalog.DirectoryFor(package), manifest.Assembly)));
        using var module = (IRuntimeModule)Activator.CreateInstance(assembly.GetType(manifest.EntryType, throwOnError: true)!)!;
        var builder = new ModuleBuilder(manifest, new TypeRegistry(8), new TypeRegistry(8));
        module.Register(builder);
        var world = new RuntimeWorld { Agent = null!, Options = new WorldOptions { Width = 20, Height = 20 } };
        world.State("flora");
        world.State("food");
        world.State("soil").Write("uptakePerSecond", .003);
        var plant = world.CreateEntity(new(10, 10)).Components["flora.plant"] = new();
        plant.Write("biomass", .87);
        if (hot)
        {
            var emitter = world.CreateEntity(new(10, 10)).Components["temperature.emitter"] = new();
            emitter.Write("strength", 40.0);
            emitter.Write("radius", 24.0);
        }
        var frame = new RuntimeFrame(20, 20, 0, 0, 0, null!,
            world.Entities.Select(e => new EntitySnapshot(e.Id, e.Position,
                e.Components.ToDictionary(p => p.Key, p => ComponentSnapshot.Capture(p.Value)))).ToArray(),
            world.ModuleState.ToDictionary(p => p.Key, p => ComponentSnapshot.Capture(p.Value)));
        string before = JsonSerializer.Serialize(world);
        var metrics = builder.Metrics.SelectMany(measure => measure(frame)).ToDictionary();
        Assert.Equal(1024, metrics["habitatSamples"]);
        Assert.InRange(metrics["openHabitatSamples"], 1, 1023);
        Assert.Equal(.87, metrics["maxPlantBiomass"]);
        Assert.Equal(1, metrics["seedMaturePlants"]);
        Assert.Equal(hot ? 0 : metrics["openHabitatSamples"], metrics["viableOpenHabitatAtFullUptake"]);
        Assert.Equal(hot ? metrics["openHabitatSamples"] : 0, metrics["heatBlockedOpenHabitatAtFullUptake"]);
        Assert.Equal(1, metrics["seedReadyParents"]);
        Assert.True(metrics["seedOpenReachReady"] > 0);
        Assert.Equal(hot ? 0 : metrics["seedOpenReachReady"], metrics["seedViableReachReady"]);
        Assert.True(hot ? metrics["minCoolingForHeatBlockedSite"] > 0 : metrics["minCoolingForHeatBlockedSite"] == 0);
        Assert.Equal(before, JsonSerializer.Serialize(world));
    }

    [Theory]
    [InlineData(.87, 0, 3, 1, 1)]
    [InlineData(.87, 3, 3, 1, 0)]
    [InlineData(.87, 0, 1, 1, 0)]
    [InlineData(.80, 0, 3, 0, 0)]
    public void SeparatesSeedMaturityTimerCapacityAndInheritedReach(double mass, double timer, int cap, int mature, int ready)
    {
        using var packages = new GardenTests.GardenPackages();
        var catalog = new PackageCatalog(packages.Options.PackageRoot);
        var package = new PackageReference("flora", GardenTests.FloraVersion);
        var manifest = catalog.Read(package) with
        {
            Settings = JsonSerializer.SerializeToElement(new { habitatDiagnostics = true, heritableDispersal = true, maximumPlants = cap })
        };
        var assembly = Assembly.Load(File.ReadAllBytes(Path.Combine(catalog.DirectoryFor(package), manifest.Assembly)));
        using var module = (IRuntimeModule)Activator.CreateInstance(assembly.GetType(manifest.EntryType, throwOnError: true)!)!;
        var builder = new ModuleBuilder(manifest, new TypeRegistry(8), new TypeRegistry(8));
        module.Register(builder);
        var position = new Position(10, 10);
        var data = new ComponentData();
        data.Write("biomass", mass);
        data.Write("seedInSeconds", timer);
        data.Write("dispersalTrait", -1.0); // annulus 4.2..9.8; seed spacing 5 still applies
        var entity = new EntitySnapshot(1, position, new Dictionary<string, ComponentSnapshot>
        { ["flora.plant"] = ComponentSnapshot.Capture(data) });
        var frame = new RuntimeFrame(20, 20, 0, 0, 0, null!, [entity],
            new Dictionary<string, ComponentSnapshot> { ["flora"] = ComponentSnapshot.Capture(new ComponentData()) });
        int reachable = 0;
        for (int iy = 0; iy < 32; iy++)
        for (int ix = 0; ix < 32; ix++)
        {
            double d = new Position(20 * (ix + 0.5) / 32, 20 * (iy + 0.5) / 32).DistanceTo(position);
            if (d >= 5 && d < 9.8) reachable++;
        }

        string before = JsonSerializer.Serialize(frame);
        var metrics = builder.Metrics.SelectMany(measure => measure(frame)).ToDictionary();
        Assert.Equal(mature, metrics["seedMaturePlants"]);
        Assert.Equal(ready, metrics["seedReadyParents"]);
        Assert.Equal(cap == 1 ? 1 : 0, metrics["seedCapacityLimited"]);
        Assert.Equal(mature * reachable, metrics["seedOpenReachMature"]);
        Assert.Equal(ready * reachable, metrics["seedOpenReachReady"]);
        Assert.Equal(ready * reachable, metrics["seedViableReachReady"]);
        Assert.Equal(before, JsonSerializer.Serialize(frame));
    }

    [Fact]
    public void SameCompetitionRulesDoNotRestartTheInFlightRamp()
    {
        using var packages = new GardenTests.GardenPackages();
        var catalog = new PackageCatalog(packages.Options.PackageRoot);
        var package = new PackageReference("flora", GardenTests.FloraVersion);
        var manifest = catalog.Read(package) with
        {
            Settings = JsonSerializer.SerializeToElement(new { habitatDiagnostics = true, crowdingRadius = 8.0, competitionRampSeconds = 375 })
        };
        var assembly = Assembly.Load(File.ReadAllBytes(Path.Combine(catalog.DirectoryFor(package), manifest.Assembly)));
        using var module = (IRuntimeModule)Activator.CreateInstance(assembly.GetType(manifest.EntryType, throwOnError: true)!)!;
        module.Register(new ModuleBuilder(manifest, new TypeRegistry(8), new TypeRegistry(8)));
        var world = new RuntimeWorld { Agent = null! };
        var state = world.State("flora");
        state.Write("crowdingRampStartAge", 10L);
        state.Write("crowdingRampFrom", 7.0);
        state.Write("activeCrowdingRadius", 7.4);
        string before = JsonSerializer.Serialize(world);
        module.Migrate(world, manifest with { Version = "past" });
        Assert.Equal(before, JsonSerializer.Serialize(world));
    }

}
