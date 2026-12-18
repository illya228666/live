using ArtificialLife.Core;

namespace ArtificialLife.Modules.Garden;

/// <summary>Hunger steers existing wildlife through its normal turning physics; grazing never deletes a colony.</summary>
public sealed class RuntimeGrazing : IRuntimeModule
{
    private const string Id = "grazing", Grazer = "grazing.animal", Scar = "grazing.scar";
    private const double BiteRadius = 4, SearchRadius = 32, BiteSize = 0.42;
    private const double ReserveCapacity = 0.6, ReturnHalfLifeSeconds = 20;
    private double nutrientReturnFraction;
    private bool boarLifecycle;

    public void Register(ModuleBuilder builder)
    {
        builder.PhysicalParts.Add(new("animal-body", "Туловище", "body", "#9d8064", Fibres: 1));
        builder.PhysicalParts.Add(new("leg", "Опора", "leg", "#a98b71", Support: 1 / .3));
        nutrientReturnFraction = builder.Settings.Number("nutrientReturnFraction", 0);
        boarLifecycle = builder.Settings.Boolean("boarLifecycle");
        if (boarLifecycle) builder.Organisms.Add(new("Кабан", BoarLifecycle.CreateFounder, (world, entity, amount) =>
        {
            var life = entity.Require(BoarLifecycle.Component);
            life.Write("bodyMass", life.Read<double>("bodyMass") + amount);
            var state = world.State(Id);
            state.Write("founderMass", state.Read<double>("founderMass") + amount);
        }, animal => animal.Require(BoarLifecycle.Component).Read<double>("bodyMass")));
        if (!double.IsFinite(nutrientReturnFraction) || nutrientReturnFraction is < 0 or > 1)
            throw new InvalidDataException("Grazing nutrientReturnFraction must be between 0 and 1.");
        builder.Components.Add(new(Grazer, 1, (_, e) => e.Components.ContainsKey("wildlife.boar"), (_, _, data) =>
        {
            data.Write("hunger", 0.6); data.Write("biteInSeconds", 0.0);
        }));
        builder.Components.Add(new(Scar, 1, (_, e) => e.Components.ContainsKey("flora.plant"), (_, _, data) => data.Write("pressure", 0.0)));
        if (boarLifecycle || builder.Manifest.Schemas.ContainsKey(BoarLifecycle.Component))
            builder.Components.Add(new(BoarLifecycle.Component, 1, (_, _) => false, (_, _, _) => { }));
        builder.Systems.Add(new("grazing.feed", Update, ["flora.grow", "wildlife.move"]));
        if (boarLifecycle) builder.Metrics.Add(BoarLifecycle.Measure);
        builder.Metrics.Add(frame => new[] {
            KeyValuePair.Create("bites", (double)frame.ModuleState[Id].Read<long>("bites")),
            KeyValuePair.Create("hungry", (double)frame.Entities.Count(e => e.Components.TryGetValue(Grazer, out var data) && data.Read<double>("hunger") >= 0.35)),
            KeyValuePair.Create("grazedPlants", (double)frame.Entities.Count(e => e.Components.TryGetValue(Scar, out var data) && data.Read<double>("pressure") > 0.1)),
            KeyValuePair.Create("consumedMass", frame.ModuleState[Id].Read<double>("consumedMass")),
            KeyValuePair.Create("reserveMass", frame.Entities.Sum(e => e.Components.TryGetValue(Grazer, out var data) ? data.Read<double>("reserveMass") : 0)),
            KeyValuePair.Create("returnedMass", frame.ModuleState[Id].Read<double>("returnedMass")),
            KeyValuePair.Create("externalizedMass", frame.ModuleState[Id].Read<double>("externalizedMass")) });
    }

    public void Migrate(RuntimeWorld world, ModuleManifest? previous)
    {
        var state = world.State(Id);
        if (boarLifecycle)
        {
            // Same-batch migrations may run before Wildlife. Its movement system
            // always runs before feeding, so a first step can finish that install.
            if (world.ModuleState.ContainsKey("wildlife"))
                BoarLifecycle.Install(world, state);
        }
        else if (state.Read<bool>("lifecycleInstalled"))
            throw new InvalidDataException("A world with boar lifecycles must retain the mechanic.");
    }

    private void Update(RuntimeWorld world)
    {
        double dt = world.Options.TimeStep;
        double retained = Math.Exp(-Math.Log(2) * dt / ReturnHalfLifeSeconds);
        var state = world.State(Id);
        bool needsFounders = boarLifecycle && !state.Read<bool>("lifecycleInstalled");
        if (needsFounders) BoarLifecycle.Install(world, state);
        world.ModuleState.TryGetValue(RuntimeSoil.Id, out var soilState);
        SoilExchange? soil = null;
        var lifecycle = boarLifecycle ? new BoarLifecycle(world, state, Deposit) : null;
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
                    Deposit(animal.Position, released);
                    returned += released;
                }
            }
            animal.Components.TryGetValue(BoarLifecycle.Component, out var life);
            if (life is not null && !needsFounders)
                BoarLifecycle.RequireMovement(animal, world.Age);
            double hunger = life is null ? Math.Min(1, data.Read<double>("hunger") + 0.012 * dt) : BoarLifecycle.Hunger(life);
            double biteIn = Math.Max(0, data.Read<double>("biteInSeconds") - dt);
            var food = life is null || BoarLifecycle.CanGraze(world, life)
                ? FindFood(animal, plants) : null;
            if ((life is null ? hunger >= 0.35 : BoarLifecycle.WantsFood(life)) && food is not null)
            {
                // Only choose a direction; Wildlife still owns speed, turn limits, collisions and RNG.
                if (life is null)
                    animal.Require("wildlife.boar").Write("targetHeading", Math.Atan2(food.Position.Y - animal.Position.Y, food.Position.X - animal.Position.X));
                if (biteIn <= 0 && food.Position.DistanceTo(animal.Position) <= BiteRadius)
                {
                    var plant = food.Require("flora.plant");
                    double before = plant.Read<double>("biomass");
                    double after = Math.Max(0.12, before - BiteSize * (life is null ? 1 : BoarLifecycle.BodyScale(life)));
                    plant.Write("biomass", after);
                    double removed = before - after;
                    double stored = Math.Min(ReserveCapacity - reserve, removed * nutrientReturnFraction);
                    double assimilated = life is null ? 0 : lifecycle!.Assimilate(life, (removed - stored) * 0.8);
                    consumed += removed;
                    externalized += removed - stored - assimilated;
                    reserve += stored;
                    food.Require(Scar).Write("pressure", 1.0);
                    hunger = life is null ? Math.Max(0, hunger - 0.38) : BoarLifecycle.Hunger(life);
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
        lifecycle?.Update(plants);
        soil?.Commit();
        if (consumed > 0) state.Write("consumedMass", state.Read<double>("consumedMass") + consumed);
        if (returned > 0) state.Write("returnedMass", state.Read<double>("returnedMass") + returned);
        if (externalized > 0) state.Write("externalizedMass", state.Read<double>("externalizedMass") + externalized);

        void Deposit(Position position, double mass)
        {
            soil ??= new SoilExchange(soilState!, world.Options);
            soil.Deposit(soil.CellAt(position), mass);
        }
    }

    internal static RuntimeEntity? FindFood(RuntimeEntity animal, RuntimeEntity[] plants) => plants
        .Where(e => e.Require("flora.plant").Read<double>("biomass") >= 0.45 &&
            e.Position.DistanceTo(animal.Position) <= SearchRadius)
        .MinBy(e => e.Position.DistanceTo(animal.Position));
}
