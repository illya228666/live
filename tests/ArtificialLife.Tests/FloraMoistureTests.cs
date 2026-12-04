using System.Text.Json;
using ArtificialLife.Core;
using System.Reflection;
using ArtificialLife.Application;
using Xunit;

namespace ArtificialLife.Tests;

public sealed class FloraMoistureTests
{
    [Fact]
    public void WaterOnlyChangesLocalRootDemandAndNeverCreatesMinerals()
    {
        var world = World();
        var control = world.Copy();
        var pilotStep = Grow(.1);
        var controlStep = Grow(0);
        pilotStep(world);
        controlStep(control);
        var roots = Roots(world);
        Assert.Equal(0.0027, roots[0].Require("soil.root").Read<double>("uptakePerSecond"), 12);
        Assert.Equal(0.0033, roots[1].Require("soil.root").Read<double>("uptakePerSecond"), 12);
        Assert.All(Roots(control), r => Assert.Equal(0.003, r.Require("soil.root").Read<double>("uptakePerSecond"), 12));
        Assert.Equal(0, roots[0].Require("flora.plant").Read<double>("wetRootUptake"));
        Assert.Equal(0.0033, roots[1].Require("flora.plant").Read<double>("wetRootUptake"), 12);
        var state = world.State("soil");
        var reloaded = JsonSerializer.Deserialize<RuntimeWorld>(JsonSerializer.Serialize(world))!;
        for (int i = 0; i < 50; i++) { pilotStep(world); pilotStep(reloaded); }
        Assert.Equal(JsonSerializer.Serialize(world), JsonSerializer.Serialize(reloaded));
        Assert.Equal(256, state.Read<double[]>("mineral").Sum() + state.Read<double>("rootUptake"), 10);
        Assert.Equal(0.0, world.Entities.Single(e => e.Position == new Position(20, 50)
            && e.Components.ContainsKey("water-cycle.ground")).Require("water-cycle.ground").Read<double>("wetness"));
        Assert.Equal(1.0, world.Entities.Single(e => e.Position == new Position(80, 50)
            && e.Components.ContainsKey("water-cycle.ground")).Require("water-cycle.ground").Read<double>("wetness"));
    }

    [Fact]
    public void NoWeatherMeansExactFallbackAndInterpolationHasNoCellBoundaryJump()
    {
        var world = World();
        var control = world.Copy();
        world.Entities.RemoveAll(e => e.Components.ContainsKey("water-cycle.ground"));
        control.Entities.RemoveAll(e => e.Components.ContainsKey("water-cycle.ground"));
        Grow(.1)(world);
        Grow(0)(control);
        Assert.Equal(JsonSerializer.Serialize(control), JsonSerializer.Serialize(world));

        var mid = World();
        Roots(mid)[0].Position = new Position(50, 50);
        Grow(.1)(mid);
        Assert.Equal(0.003, Roots(mid)[0].Require("soil.root").Read<double>("uptakePerSecond"), 12);
    }

    private static RuntimeEntity[] Roots(RuntimeWorld w) => w.Entities.Where(e => e.Components.ContainsKey("soil.root")).ToArray();

    private static RuntimeWorld World()
    {
        var w = new RuntimeWorld { Agent = null! };
        var soil = w.State("soil");
        soil.Write("uptakePerSecond", 0.003);
        soil.Write("organic", new double[256]);
        soil.Write("mineral", Enumerable.Repeat(1.0, 256).ToArray());
        foreach (var (x, wetness) in new[] { (20.0, 0.0), (80.0, 1.0) })
        {
            var p = new Position(x, 50);
            var plant = w.CreateEntity(p);
            plant.Components["flora.plant"] = new();
            plant.Require("flora.plant").Write("biomass", .4);
            plant.Require("flora.plant").Write("seedInSeconds", 100.0);
            plant.Components["soil.root"] = new();
            var rain = w.CreateEntity(p);
            rain.Components["water-cycle.ground"] = new();
            rain.Require("water-cycle.ground").Write("wetness", wetness);
        }
        return w;
    }

    private static Action<RuntimeWorld> Grow(double moistureUptakeStrength)
    {
        const string assembly = "ArtificialLife.Modules.Garden";
        var path = Path.Combine(RuntimeDefaults.RepositoryRoot(), "src", assembly, "bin", "Release", "net10.0", assembly + ".dll");
        var type = Assembly.LoadFrom(path).GetType(assembly + ".RuntimeFlora", throwOnError: true)!;
        var pack = new ModuleManifest("flora", "test", 1, "test.dll", type.FullName!)
        { Settings = JsonSerializer.SerializeToElement(new { moistureUptakeStrength }) };
        var module = (IRuntimeModule)Activator.CreateInstance(type)!;
        var builder = new ModuleBuilder(pack, new TypeRegistry(8), new TypeRegistry(8));
        module.Register(builder);
        return Assert.Single(builder.Systems).Update;
    }
}
