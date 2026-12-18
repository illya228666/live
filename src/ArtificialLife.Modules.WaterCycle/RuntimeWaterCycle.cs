using ArtificialLife.Core;

namespace ArtificialLife.Modules.WaterCycle;

/// <summary>A bounded, closed water cycle. Rendering only reads physical state.</summary>
public sealed class RuntimeWaterCycle : IRuntimeModule
{
    private const string Id = "water-cycle", Ground = Id + ".ground", Cloud = Id + ".cloud";
    private const int Side = 6;
    private const double Period = 180, InitialWetness = 0.30, InitialVapor = 6;
    private const double Evaporation = 0.006, HeatEvaporation = 0.024, Precipitation = 0.21;

    public void Register(ModuleBuilder builder)
    {
        builder.Components.Add(new(Ground, 1, (_, _) => false, (_, _, _) => { }));
        builder.Components.Add(new(Cloud, 1, (_, _) => false, (_, _, _) => { }));
        builder.Systems.Add(new(Id + ".exchange", Exchange, []));
        double mutationSensitivity = builder.Settings.Number("mutationSensitivity", .5);
        builder.MutationInfluences.Add(new("water", (world, position) =>
        {
            var nearest = world.Entities.Where(e => e.Components.ContainsKey(Ground))
                .MinBy(e => e.Position.DistanceTo(position));
            return nearest is null ? 1 : 1 + mutationSensitivity * Math.Abs(nearest.Require(Ground).Read<double>("wetness") - InitialWetness);
        }));
        builder.Metrics.Add(Measure);
    }

    public void Migrate(RuntimeWorld world, ModuleManifest? previous)
    {
        if (previous is not null) return;
        var state = world.State(Id);
        state.Write("phase", 0.0);
        state.Write("vapor", InitialVapor);
        state.Write("totalWater", Side * Side * InitialWetness + InitialVapor);
        var cloud = world.CreateEntity(CloudAt(world.Options, 0)).Components[Cloud] = new();
        cloud.Write("rain", 0.0);
        cloud.Write("width", Radius(world.Options) * 2);
        for (int iy = 0; iy < Side; iy++)
        for (int ix = 0; ix < Side; ix++)
        {
            var position = new Position((ix + 0.5) * world.Options.Width / Side,
                (iy + 0.5) * world.Options.Height / Side);
            var ground = world.CreateEntity(position).Components[Ground] = new();
            ground.Write("wetness", InitialWetness);
            ground.Write("width", Math.Min(world.Options.Width, world.Options.Height) / Side * 1.65);
        }
    }

    private static double Radius(WorldOptions options) => Math.Min(options.Width, options.Height) * 0.32;
    private static Position CloudAt(WorldOptions options, double phase) =>
        new(options.Width * (0.50 + 0.48 * Math.Sin(phase)),
            options.Height * (0.50 + 0.24 * Math.Sin(phase + 0.95)));

    private static void Exchange(RuntimeWorld world)
    {
        var state = world.State(Id);
        var cloud = world.Entities.Single(e => e.Components.ContainsKey(Cloud));
        double dt = world.Options.TimeStep;
        double phase = (state.Read<double>("phase") + Math.Tau * ((dt % Period) / Period)) % Math.Tau;
        state.Write("phase", phase);
        cloud.Position = CloudAt(world.Options, phase);

        var cells = world.Entities.Where(e => e.Components.ContainsKey(Ground)).ToArray();
        var sources = world.Entities.Where(e => e.Components.ContainsKey("temperature.emitter"))
            .Select(e => (e.Position, Radius: e.Require("temperature.emitter").Read<double>("radius"),
                Strength: e.Require("temperature.emitter").Read<double>("strength"))).Where(x => x.Radius > 0).ToArray();
        double radius = Radius(world.Options);
        var weights = new double[cells.Length];
        double weightSum = 0, evaporated = 0;
        for (int i = 0; i < cells.Length; i++)
        {
            var cell = cells[i];
            var ground = cell.Require(Ground);
            double heat = 0;
            foreach (var source in sources)
            {
                double d = cell.Position.DistanceTo(source.Position) / source.Radius;
                heat += source.Strength * Math.Exp(-0.5 * d * d);
            }
            double stress = Math.Clamp(heat / 40, 0, 1);
            double wetness = ground.Read<double>("wetness");
            double evaporation = wetness * (1 - Math.Exp(-(Evaporation + HeatEvaporation * stress) * dt));
            ground.Write("wetness", wetness - evaporation);
            evaporated += evaporation;
            double influence = Math.Max(0, 1 - cell.Position.DistanceTo(cloud.Position) / radius);
            weightSum += weights[i] = influence * influence;
        }

        double vapor = state.Read<double>("vapor") + evaporated;
        double budget = vapor * (1 - Math.Exp(-Precipitation * dt));
        double deposited = 0;
        for (int i = 0; i < cells.Length && weightSum > 0; i++)
        {
            var ground = cells[i].Require(Ground);
            double wetness = ground.Read<double>("wetness");
            double rain = Math.Min(1 - wetness, Math.Min(budget - deposited, budget * weights[i] / weightSum));
            if (rain <= 0) continue;
            ground.Write("wetness", wetness + rain);
            deposited += rain;
        }
        state.Write("vapor", Math.Max(0, vapor - deposited));
        state.Write("evaporated", state.Read<double>("evaporated") + evaporated);
        state.Write("precipitated", state.Read<double>("precipitated") + deposited);
        cloud.Require(Cloud).Write("rain", deposited / dt);
    }

    private static IEnumerable<KeyValuePair<string, double>> Measure(RuntimeFrame frame)
    {
        var state = frame.ModuleState[Id];
        var ground = frame.Entities.Where(e => e.Components.ContainsKey(Ground))
            .Select(e => e.Components[Ground].Read<double>("wetness")).ToArray();
        double plantWater = frame.Entities.Sum(e => e.Components.TryGetValue("flora.plant", out var plant)
            ? plant.Read<double>("waterReserve") : 0);
        double soil = ground.Sum(), vapor = state.Read<double>("vapor");
        return [
            KeyValuePair.Create("soilWater", soil),
            KeyValuePair.Create("vapor", vapor),
            KeyValuePair.Create("plantWater", plantWater),
            KeyValuePair.Create("waterBalanceError", soil + vapor + plantWater - state.Read<double>("totalWater")),
            KeyValuePair.Create("precipitated", state.Read<double>("precipitated")),
            KeyValuePair.Create("evaporated", state.Read<double>("evaporated")),
            KeyValuePair.Create("transpired", state.Read<double>("transpired")),
            KeyValuePair.Create("wetCells", (double)ground.Count(x => x >= .45)),
            KeyValuePair.Create("rainRate", frame.Entities.Single(e => e.Components.ContainsKey(Cloud)).Components[Cloud].Read<double>("rain"))
        ];
    }
}
