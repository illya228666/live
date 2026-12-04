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
