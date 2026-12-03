using ArtificialLife.Core;

namespace ArtificialLife.Modules.Garden;

/// <summary>Hunger steers existing wildlife through its normal turning physics; grazing never deletes a colony.</summary>
public sealed class RuntimeGrazing : IRuntimeModule
{
    private const string Id = "grazing", Grazer = "grazing.animal", Scar = "grazing.scar";
    private const double BiteRadius = 4, SearchRadius = 32, BiteSize = 0.42;
    private const double ReserveCapacity = 0.6, ReturnHalfLifeSeconds = 20;
    private double nutrientReturnFraction;

    public void Register(ModuleBuilder builder)
    {
        nutrientReturnFraction = builder.Settings.Number("nutrientReturnFraction", 0);
        if (!double.IsFinite(nutrientReturnFraction) || nutrientReturnFraction is < 0 or > 1)
            throw new InvalidDataException("Grazing nutrientReturnFraction must be between 0 and 1.");
        builder.Components.Add(new(Grazer, 1, (_, e) => e.Components.ContainsKey("wildlife.boar"), (_, _, data) =>
        {
            data.Write("hunger", 0.6); data.Write("biteInSeconds", 0.0);
        }));
        builder.Components.Add(new(Scar, 1, (_, e) => e.Components.ContainsKey("flora.plant"), (_, _, data) => data.Write("pressure", 0.0)));
        builder.Systems.Add(new("grazing.feed", Update, ["flora.grow", "wildlife.move"]));
        builder.Metrics.Add(frame => new[] {
            KeyValuePair.Create("bites", (double)frame.ModuleState[Id].Read<long>("bites")),
            KeyValuePair.Create("hungry", (double)frame.Entities.Count(e => e.Components.TryGetValue(Grazer, out var data) && data.Read<double>("hunger") >= 0.35)),
            KeyValuePair.Create("grazedPlants", (double)frame.Entities.Count(e => e.Components.TryGetValue(Scar, out var data) && data.Read<double>("pressure") > 0.1)),
            KeyValuePair.Create("consumedMass", frame.ModuleState[Id].Read<double>("consumedMass")),
            KeyValuePair.Create("reserveMass", frame.Entities.Sum(e => e.Components.TryGetValue(Grazer, out var data) ? data.Read<double>("reserveMass") : 0)),
            KeyValuePair.Create("returnedMass", frame.ModuleState[Id].Read<double>("returnedMass")),
            KeyValuePair.Create("externalizedMass", frame.ModuleState[Id].Read<double>("externalizedMass")) });
    }

    public void Migrate(RuntimeWorld world, ModuleManifest? previous) => world.State(Id);

    private void Update(RuntimeWorld world)
    {
        double dt = world.Options.TimeStep;
        double retained = Math.Exp(-Math.Log(2) * dt / ReturnHalfLifeSeconds);
        var state = world.State(Id);
        world.ModuleState.TryGetValue(RuntimeSoil.Id, out var soilState);
        SoilExchange? soil = null;
        double consumed = 0, returned = 0, externalized = 0;
        var plants = world.Entities.Where(e => e.Components.ContainsKey("flora.plant")).ToArray();
        foreach (var plant in plants)
            if (plant.Components.TryGetValue(Scar, out var scar)) scar.Write("pressure", scar.Read<double>("pressure") * Math.Exp(-dt / 16));
        foreach (var animal in world.Entities.Where(e => e.Components.ContainsKey(Grazer)))
        {
            var data = animal.Require(Grazer);
            // Release the previous load at the position reached by wildlife.move.
            double previousReserve = data.Read<double>("reserveMass");
            double reserve = previousReserve * retained;
            double released = previousReserve - reserve;
            if (released > 0)
            {
                if (soilState is null) externalized += released;
                else
                {
                    soil ??= new SoilExchange(soilState, world.Options);
                    soil.Deposit(soil.CellAt(animal.Position), released);
                    returned += released;
                }
            }
            double hunger = Math.Min(1, data.Read<double>("hunger") + 0.012 * dt);
            double biteIn = Math.Max(0, data.Read<double>("biteInSeconds") - dt);
            var food = plants.Where(e => e.Require("flora.plant").Read<double>("biomass") >= 0.45 &&
                e.Position.DistanceTo(animal.Position) <= SearchRadius).MinBy(e => e.Position.DistanceTo(animal.Position));
            if (hunger >= 0.35 && food is not null)
            {
                // Only choose a direction; Wildlife still owns speed, turn limits, collisions and RNG.
                animal.Require("wildlife.boar").Write("targetHeading", Math.Atan2(food.Position.Y - animal.Position.Y, food.Position.X - animal.Position.X));
                if (biteIn <= 0 && food.Position.DistanceTo(animal.Position) <= BiteRadius)
                {
                    var plant = food.Require("flora.plant");
                    double before = plant.Read<double>("biomass");
                    double after = Math.Max(0.12, before - BiteSize);
                    plant.Write("biomass", after);
                    double removed = before - after;
                    double stored = Math.Min(ReserveCapacity - reserve, removed * nutrientReturnFraction);
                    consumed += removed;
                    externalized += removed - stored;
                    reserve += stored;
                    food.Require(Scar).Write("pressure", 1.0);
                    hunger = Math.Max(0, hunger - 0.38);
                    biteIn = 4;
                    state.Write("bites", state.Read<long>("bites") + 1);
                }
            }
            data.Write("hunger", hunger); data.Write("biteInSeconds", biteIn);
            double returning = soilState is null ? 0 : released / dt;
            if (returning != data.Read<double>("soilReturnPerSecond"))
                data.Write("soilReturnPerSecond", returning);
            if (reserve != previousReserve) data.Write("reserveMass", reserve);
        }
        soil?.Commit();
        if (consumed > 0) state.Write("consumedMass", state.Read<double>("consumedMass") + consumed);
        if (returned > 0) state.Write("returnedMass", state.Read<double>("returnedMass") + returned);
        if (externalized > 0) state.Write("externalizedMass", state.Read<double>("externalizedMass") + externalized);
    }
}
