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
        Assert.Equal(before, JsonSerializer.Serialize(world));
    }
}
