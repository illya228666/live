using System.Reflection;
using System.Text.Json;
using ArtificialLife.Application;
using ArtificialLife.Core;
using ArtificialLife.Modules.WaterCycle;
using Xunit;

namespace ArtificialLife.Tests;

public sealed class WaterCycleTests
{
    [Fact]
    public void RainMovesAcrossTheMapAndLeavesAConservedWetTrail()
    {
        using var module = new RuntimeWaterCycle();
        var world = new RuntimeWorld();
        module.Migrate(world, null);
        var step = Step(module);
        var cloud = world.Entities.Single(e => e.Components.ContainsKey("water-cycle.cloud"));
        var start = cloud.Position;
        double total = world.State("water-cycle").Read<double>("totalWater");
        for (int i = 0; i < 720; i++)
        {
            step(world);
            var ground = Ground(world);
            Assert.All(ground, amount => Assert.InRange(amount, 0, 1));
            Assert.Equal(total, ground.Sum() + world.State("water-cycle").Read<double>("vapor"), 10);
            Assert.True(world.Contains(cloud.Position));
            if (i == 39) Assert.True(cloud.Position.DistanceTo(start) > 20);
        }
        Assert.Equal(36, Ground(world).Length);
        Assert.True(Ground(world).Max() - Ground(world).Min() > .2);
        Assert.True(world.State("water-cycle").Read<double>("precipitated") > 0);
        Assert.True(world.State("water-cycle").Read<double>("evaporated") > 0);
    }

    [Fact]
    public void HeatDriesASiteAndWaterReturnsToTheAtmosphere()
    {
        using var module = new RuntimeWaterCycle();
        var cool = new RuntimeWorld();
        module.Migrate(cool, null);
        var hot = cool.Copy();
        var drySite = hot.Entities.First(e => e.Components.ContainsKey("water-cycle.ground"));
        var emitter = hot.CreateEntity(drySite.Position).Components["temperature.emitter"] = new();
        emitter.Write("radius", 2.0);
        emitter.Write("strength", 40.0);
        var step = Step(module);
        step(cool);
        step(hot);
        Assert.True(Ground(hot)[0] < Ground(cool)[0]);
        Assert.True(hot.State("water-cycle").Read<double>("evaporated") >
            cool.State("water-cycle").Read<double>("evaporated"));
    }

    [Fact]
    public void MigrationDoesNotRefillTheWorldAndSerializationContinuesExactly()
    {
        using var module = new RuntimeWaterCycle();
        var manifest = Manifest();
        var world = new RuntimeWorld { Agent = null! };
        module.Migrate(world, null);
        var step = Step(module);
        for (int i = 0; i < 25; i++) step(world);
        var reloaded = JsonSerializer.Deserialize<RuntimeWorld>(JsonSerializer.Serialize(world))!;
        module.Migrate(reloaded, manifest);
        for (int i = 0; i < 265; i++) { step(world); step(reloaded); }
        Assert.Equal(JsonSerializer.Serialize(world), JsonSerializer.Serialize(reloaded));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CompetingRootsSplitLocalWaterAndPlantStorageBalancesVapor(bool reverse)
    {
        using var module = new RuntimeWaterCycle();
        var world = new RuntimeWorld();
        module.Migrate(world, null);
        var cells = world.Entities.Where(e => e.Components.ContainsKey("water-cycle.ground")).ToArray();
        var state = world.State("water-cycle");
        var first = world.CreateEntity(cells[0].Position);
        first.Components["flora.plant"] = new();
        var second = world.CreateEntity(cells[0].Position);
        second.Components["flora.plant"] = new();
        var dry = world.CreateEntity(cells[^1].Position);
        dry.Components["flora.plant"] = new();
        cells[^1].Require("water-cycle.ground").Write("wetness", 0.0);
        state.Write("vapor", state.Read<double>("vapor") + 0.3);

        var before = Metrics(module, world);
        Assert.Equal(0d, before["plantWater"]);
        Assert.Equal(0d, before["transpired"]);
        Assert.Equal(0d, before["waterBalanceError"], 10);

        var exchange = new Exchange(world);
        Assert.True(exchange.Available);
        if (reverse) { exchange.Claim(second, .6); exchange.Claim(first, .3); }
        else { exchange.Claim(first, .3); exchange.Claim(second, .6); }
        exchange.Claim(dry, .3);
        double less, more;
        if (reverse) { more = exchange.Uptake(second); less = exchange.Uptake(first); }
        else { less = exchange.Uptake(first); more = exchange.Uptake(second); }
        Assert.Equal(.1, less, 10);
        Assert.Equal(.2, more, 10);
        Assert.Equal(0d, exchange.Uptake(dry));
        first.Require("flora.plant").Write("waterReserve", less);
        second.Require("flora.plant").Write("waterReserve", more - .04);
        exchange.ReturnVapor(.04);
        exchange.Commit();

        var after = Metrics(module, world);
        Assert.Equal(0d, cells[0].Require("water-cycle.ground").Read<double>("wetness"), 10);
        Assert.Equal(.3, cells[1].Require("water-cycle.ground").Read<double>("wetness"), 10);
        Assert.Equal(.26, after["plantWater"], 10);
        Assert.Equal(.04, after["transpired"], 10);
        Assert.Equal(before["vapor"] + .04, after["vapor"], 10);
        Assert.Equal(0d, after["waterBalanceError"], 10);
    }

    [Fact]
    public void RootsDoNotCreateWaterReservoirsWhenTheModuleIsAbsent()
    {
        var world = new RuntimeWorld();
        var plant = world.CreateEntity(new(0, 0));
        var exchange = new Exchange(world);
        Assert.False(exchange.Available);
        exchange.Claim(plant, 1);
        Assert.Equal(0d, exchange.Uptake(plant));
        exchange.ReturnVapor(.1);
        exchange.Commit();
        Assert.Empty(world.ModuleState);
    }

    private static Dictionary<string, double> Metrics(IRuntimeModule module, RuntimeWorld world)
    {
        var builder = new ModuleBuilder(Manifest(), new TypeRegistry(8), new TypeRegistry(8));
        module.Register(builder);
        var frame = new RuntimeFrame(world.Options.Width, world.Options.Height, world.Age, world.Time, 0, null!,
            world.Entities.Select(e => new EntitySnapshot(e.Id, e.Position,
                e.Components.ToDictionary(x => x.Key, x => ComponentSnapshot.Capture(x.Value)))).ToArray(),
            world.ModuleState.ToDictionary(x => x.Key, x => ComponentSnapshot.Capture(x.Value)));
        return builder.Metrics.SelectMany(measure => measure(frame)).ToDictionary();
    }

    private sealed class Exchange(RuntimeWorld world)
    {
        private static readonly Type Type = LoadType();
        private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
        private readonly object exchange = Activator.CreateInstance(Type, Flags, null, [world], null)!;
        internal bool Available => (bool)Type.GetProperty("Available", Flags)!.GetValue(exchange)!;
        internal void Claim(RuntimeEntity plant, double amount) => Invoke("Claim", plant, 2d, amount);
        internal double Uptake(RuntimeEntity plant) => (double)Invoke("Uptake", plant)!;
        internal void ReturnVapor(double amount) => Invoke("ReturnVapor", amount);
        internal void Commit() => Invoke("Commit");
        private object? Invoke(string method, params object[] args) => Type.GetMethod(method, Flags)!.Invoke(exchange, args);

        private static Type LoadType()
        {
            const string assembly = "ArtificialLife.Modules.Garden";
            var configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
            var path = Path.Combine(RuntimeDefaults.RepositoryRoot(), "src", assembly, "bin", configuration,
                "net10.0", assembly + ".dll");
            return Assembly.LoadFrom(path).GetType(assembly + ".RootWaterExchange", throwOnError: true)!;
        }
    }

    private static double[] Ground(RuntimeWorld world) => world.Entities
        .Where(e => e.Components.ContainsKey("water-cycle.ground"))
        .Select(e => e.Require("water-cycle.ground").Read<double>("wetness")).ToArray();

    private static ModuleManifest Manifest() =>
        new("water-cycle", "test", 1, "test.dll", typeof(RuntimeWaterCycle).FullName!);

    private static Action<RuntimeWorld> Step(IRuntimeModule module)
    {
        var builder = new ModuleBuilder(Manifest(), new TypeRegistry(8), new TypeRegistry(8));
        module.Register(builder);
        return Assert.Single(builder.Systems).Update;
    }
}
