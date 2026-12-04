using ArtificialLife.Core;
using ArtificialLife.Hosting;
using Xunit;

namespace ArtificialLife.Tests;

public sealed class PublicMapLayersTests
{
    [Fact]
    public void SoilUsesTheActualRowMajorStocksAndMoistureUsesCellPositions()
    {
        var scene = Frame([Entity(1, 15, 15, "water-cycle.ground", Data("wetness", .75)),
            Entity(2, 5, 5, "water-cycle.ground", Data("wetness", .1)),
            Entity(3, 5, 15, "water-cycle.ground", Data("wetness", .4)),
            Entity(4, 15, 5, "water-cycle.ground", Data("wetness", .2))],
            new() { ["soil"] = ComponentSnapshot.Capture(Data("mineral", new double[] { 0, 3, 4, .5 })) });
        var layers = PublicMapLayers.Project(scene);
        Assert.Equal(new double[] { 0, 3, 4, .5 }, layers.Single(x => x.Id == "minerals").Grid!.Values);
        Assert.Equal(new double[] { 10, 20, 40, 75 }, layers.Single(x => x.Id == "moisture").Grid!.Values);
        Assert.DoesNotContain(layers, x => x.Id == "temperature");
    }

    [Fact]
    public void HeatUsesAmbientAndTheLiveOscillation()
    {
        var emitter = Data("strength", 20.0);
        emitter.Write("radius", 3.0);
        emitter.Write("period", 4.0);
        emitter.Write("amplitude", .5);
        var scene = Frame([Entity(1, 10.3125, 10.3125, "temperature.emitter", emitter)],
            new() { ["temperature"] = ComponentSnapshot.Capture(Data("ambient", 18.0)) });
        var grid = Assert.Single(PublicMapLayers.Project(scene)).Grid!;
        Assert.True(grid.Smooth);
        Assert.Equal(48, grid.Values[16 * 32 + 16], 10);
        Assert.InRange(grid.Values[0], 18, 19);
    }

    [Fact]
    public void OnlyRecentDepositsAndActualCarriedMatterAreHighlighted()
    {
        var transfer = Data("lastDepositAt", 0.0);
        transfer.Write("lastDepositMass", .03);
        var scene = Frame([Entity(1, 5, 5, "pollination.bloom", transfer),
            Entity(2, 5, 5, "pollination.bloom", Data("glow", .5)),
            Entity(3, 5, 6, "pollination.moth", Data("cargo", .02)),
            Entity(4, 7, 5, "grazing.animal", Data("reserveMass", .35)),
            Entity(5, 8, 8, "grazing.animal", Data("reserveMass", 0.0))],
            new() { ["pollination"] = ComponentSnapshot.Capture(Data("publishesRecentDeposits", true)) });
        var layers = PublicMapLayers.Project(scene);
        Assert.Equal("1", Assert.Single(layers.Single(x => x.Id == "pollination").Markers!).EntityId);
        Assert.Equal(new[] { "3", "4" }, layers.Single(x => x.Id == "cargo").Markers!.Select(m => m.EntityId));
        Assert.Empty(PublicMapLayers.Project(scene with { Time = 16 }).Single(x => x.Id == "pollination").Markers!);
        Assert.DoesNotContain(PublicMapLayers.Project(scene with { ModuleState = new Dictionary<string, ComponentSnapshot>() }), x => x.Id == "pollination");
    }

    [Fact]
    public void VegetationMapsBiomassPerFixedWorldAreaIncludingBoundaryPlants()
    {
        var scene = Frame([Entity(1, 2, 1, "flora.plant", Data("biomass", .5)),
            Entity(2, 8, 3, "flora.plant", Data("biomass", .25)),
            Entity(3, 160, 160, "flora.plant", Data("biomass", .125)),
            Entity(4, 15, 5, "food.apple", Data("biomass", 1.0))],
            new() { ["flora"] = ComponentSnapshot.Capture(new ComponentData()) }) with { Width = 160, Height = 160 };
        var layer = PublicMapLayers.Project(scene).Single(x => x.Id == "vegetation");
        var grid = layer.Grid!;
        Assert.Equal(16, grid.Columns);
        Assert.Equal(.75, grid.Values[0]);
        Assert.Equal(.125, grid.Values[^1]);
        Assert.Equal(0d, grid.Values[1]);
        var larger = PublicMapLayers.Project(scene with { Width = 320, Height = 320 }).Single(x => x.Id == "vegetation");
        Assert.Equal(.1875, larger.Grid!.Values[0]);
        Assert.Equal(layer.Maximum, larger.Maximum);
    }

    [Fact]
    public void ShadeHighlightsActualLightLossOnlyOnMeasuredPlants()
    {
        var scene = Frame([Entity(1, 5, 5, "flora.plant", Data("lightShare", .25)),
            Entity(2, 6, 5, "flora.plant", Data("lightShare", 1.0)),
            Entity(3, 7, 5, "flora.plant", Data("biomass", .25)),
            Entity(4, 8, 5, "flora.plant", Data("lightShare", 1.25)),
            Entity(5, 9, 5, "flora.plant", Data("lightShare", 0.0)),
            Entity(6, 10, 5, "flora.plant", Data("lightShare", .875)),
            Entity(7, 11, 5, "flora.plant", Data("lightShare", "invalid"))],
            new() { ["flora"] = ComponentSnapshot.Capture(Data("canopyEnabled", true)) });
        var layer = PublicMapLayers.Project(scene).Single(x => x.Id == "canopy-shade");
        Assert.Null(layer.Grid);
        Assert.Equal(new[] { "1", "5", "6" }, layer.Markers!.Select(m => m.EntityId));
        Assert.Equal(new[] { 75d, 100d, 12.5d }, layer.Markers!.Select(m => m.Value));
        Assert.NotEqual(layer.Markers![0].Color, layer.Markers[2].Color);
        Assert.Empty(PublicMapLayers.Project(scene with { Entities = [] }).Single(x => x.Id == "canopy-shade").Markers!);
        Assert.DoesNotContain(PublicMapLayers.Project(scene with { ModuleState = new Dictionary<string, ComponentSnapshot>
            { ["flora"] = ComponentSnapshot.Capture(new ComponentData()) } }), x => x.Id == "canopy-shade");
    }

    [Fact]
    public void GrowthLayersReportOnlyEnabledAndMeasuredPlants()
    {
        var water = Data("growthLimit", "water");
        water.Write("netGrowthPerSecond", .025);
        var light = Data("growthLimit", "light");
        light.Write("netGrowthPerSecond", -.125);
        var scene = Frame([Entity(1, 1, 1, "flora.plant", water),
            Entity(2, 2, 2, "flora.plant", light),
            Entity(3, 3, 3, "flora.plant", Data("growthLimit", "minerals")),
            Entity(4, 4, 4, "flora.plant", Data("growthLimit", "temperature")),
            Entity(5, 5, 5, "flora.plant", Data("growthLimit", "capacity")),
            Entity(6, 6, 6, "flora.plant", Data("growthLimit", "unknown")),
            Entity(7, 7, 7, "flora.plant", Data("netGrowthPerSecond", 0d)),
            Entity(8, 8, 8, "flora.plant", Data("netGrowthPerSecond", "invalid")),
            Entity(9, 9, 9, "food.apple", water),
            Entity(10, 10, 10, "flora.plant", Data("growthLimit", 42))],
            new() { ["flora"] = ComponentSnapshot.Capture(Data("resourceGrowthEnabled", true)) });

        var active = PublicMapLayers.Project(scene);
        var limits = active.Single(x => x.Id == "growth-limit").Markers!;
        Assert.Equal(new[] { "1", "2", "3", "4", "5" }, limits.Select(m => m.EntityId));
        Assert.Equal(5, limits.Select(m => m.Color).Distinct().Count());
        var growth = active.Single(x => x.Id == "growth-balance").Markers!;
        Assert.Equal(new[] { "1", "2" }, growth.Select(m => m.EntityId));
        Assert.Equal(new[] { .025, .125 }, growth.Select(m => m.Value));
        Assert.NotEqual(growth[0].Color, growth[1].Color);
        Assert.DoesNotContain(PublicMapLayers.Project(scene with { ModuleState = new Dictionary<string, ComponentSnapshot>
            { ["flora"] = ComponentSnapshot.Capture(Data("resourceGrowthEnabled", false)) } }),
            x => x.Id is "growth-limit" or "growth-balance");
    }

    private static RuntimeFrame Frame(EntitySnapshot[] entities, Dictionary<string, ComponentSnapshot> states) =>
        new(20, 20, 1, 1, 0, null!, entities, states);
    private static EntitySnapshot Entity(long id, double x, double y, string key, ComponentData component) =>
        new(id, new(x, y), new Dictionary<string, ComponentSnapshot> { [key] = ComponentSnapshot.Capture(component) });
    private static ComponentData Data<T>(string field, T value)
    {
        var data = new ComponentData();
        data.Write(field, value);
        return data;
    }
}
