using ArtificialLife.Core;

namespace ArtificialLife.Modules.Garden;

/// <summary>Persistent moths connect mature flowers to grazed colonies through feeding and pollen transfer.</summary>
public sealed class RuntimePollination : IRuntimeModule
{
    private const string Moth = "pollination.moth", Bloom = "pollination.bloom";
    private const int InitialPopulation = 6;
    private const double FlightSpeed = 6, VisitRadius = 1.5, LegacyPickupMass = 0.04;
    private double pickupBiomass, recoverySeconds, pickupMass;
    private bool reintroduce;
    private bool lifecycleEnabled, localNavigation, spreadFounders;
    private double maintenancePerSecond;

    public void Register(ModuleBuilder builder)
    {
        builder.PhysicalParts.Add(new("insect-body", "Тело", "body", "#b99554"));
        builder.PhysicalParts.Add(new("wing", "Крыло", "wing", "#e9c78a", Lift: 2));
        lifecycleEnabled = builder.Settings.Boolean("mothLifecycle");
        if (lifecycleEnabled) builder.Organisms.Add(new("Мотылёк", CreateFounder, (world, moth, amount) =>
        {
            var data = moth.Require(Moth);
            data.Write("bodyMass", data.Read<double>("bodyMass") + amount);
            var state = world.State("pollination");
            state.Write("lifeInitialMass", state.Read<double>("lifeInitialMass") + amount);
        }, moth => moth.Require(Moth).Read<double>("bodyMass")));
        localNavigation = builder.Settings.Boolean("mothLocalNavigation");
        spreadFounders = builder.Settings.Boolean("spreadFounders");
        reintroduce = builder.Settings.Boolean(LocalReintroduction.Setting);
        pickupMass = builder.Settings.Number("pickupMass", LegacyPickupMass);
        pickupBiomass = builder.Settings.Number("flowerMass", .75);
        recoverySeconds = builder.Settings.Number("flowerRecoverySeconds", 0);
        if (!double.IsFinite(pickupBiomass) || pickupBiomass <= pickupMass || !double.IsFinite(pickupMass) || pickupMass <= 0 ||
            !double.IsFinite(recoverySeconds) || recoverySeconds < 0)
            throw new InvalidDataException("Invalid flower availability settings.");
        maintenancePerSecond = builder.Settings.Number("mothMaintenancePerSecond", MothMetabolism.DefaultMaintenancePerSecond);
        if (!double.IsFinite(maintenancePerSecond) || maintenancePerSecond <= 0)
            throw new InvalidDataException("Pollination mothMaintenancePerSecond must be positive and finite.");
        if (localNavigation && !lifecycleEnabled) throw new InvalidDataException("Local moth navigation requires moth lifecycle.");
        builder.Components.Add(new(Moth, 2, (_, _) => false, (_, _, _) => { }));
        builder.Components.Add(new(Bloom, 1, (_, e) => e.Components.ContainsKey("flora.plant"), (_, _, data) => data.Write("glow", 0.0)));
        builder.Observations.Register("vision.appearance.moth.v1");
        builder.Systems.Add(new("pollination.fly", Update, ["grazing.feed"]));
        builder.Metrics.Add(frame => new[] {
            KeyValuePair.Create("moths", (double)frame.Entities.Count(e => e.Components.ContainsKey(Moth))),
            KeyValuePair.Create("visits", (double)frame.ModuleState["pollination"].Read<long>("visits")),
            KeyValuePair.Create("fertilizations", (double)frame.ModuleState["pollination"].Read<long>("fertilizations")),
            KeyValuePair.Create("recoveryAdded", frame.ModuleState["pollination"].Read<double>("recoveryAdded")),
            KeyValuePair.Create("cargoInitial", frame.ModuleState["pollination"].Read<double>("cargoInitial")),
            KeyValuePair.Create("cargoCollected", frame.ModuleState["pollination"].Read<double>("cargoCollected")),
            KeyValuePair.Create("cargoDeposited", frame.ModuleState["pollination"].Read<double>("cargoDeposited")),
            KeyValuePair.Create("cargoOnBoard", frame.Entities.Sum(e => e.Components.TryGetValue(Moth, out var data) ? data.Read<double>("cargo") : 0)) });
        if (lifecycleEnabled)
        {
            builder.Metrics.Add(MeasureLifecycle);
            builder.Finalizers.Add(world => LocalReintroduction.Release(world, world.State("pollination"), Moth,
                InitialPopulation, MothMetabolism.BodyMass + MothMetabolism.InitialReserve, MothNavigation.Radius,
                position => CreateFounder(world, position)));
        }
        if (localNavigation) builder.Metrics.Add(MothNavigation.Measure);
    }

    public void Migrate(RuntimeWorld world, ModuleManifest? previous)
    {
        var state = world.State("pollination");
        state.Write("publishesRecentDeposits", true);
        if (state.Version == 1)
        {
            double initialCargo = 0;
            foreach (var moth in world.Entities.Where(e => e.Components.ContainsKey(Moth)))
            {
                var data = moth.Require(Moth);
                // Legacy collection already deducted this mass from the donor.
                double cargo = data.Read<bool>("pollen") ? LegacyPickupMass : 0;
                data.Write("cargo", cargo);
                data.Values.Remove("pollen");
                data.Version = 2;
                initialCargo += cargo;
            }
            state.Write("cargoInitial", initialCargo);
            state.Write("cargoCollected", 0.0);
            state.Write("cargoDeposited", 0.0);
            state.Version = 2;
            if (previous is null)
            {
                var plants = world.Entities.Where(e => e.Components.ContainsKey("flora.plant")).ToArray();
                var sites = plants.ToList();
                for (int i = 0; i < InitialPopulation; i++)
                {
                    var candidates = spreadFounders && sites.Count > 0 ? sites : plants.ToList();
                    var site = candidates.Count > 0 ? candidates[(int)(world.Random("pollination") * candidates.Count)] : null;
                    if (spreadFounders && site is not null) sites.Remove(site);
                    var position = site?.Position ?? new Position(world.Options.Width / 2, world.Options.Height / 2);
                    var founder = CreateMoth(world, position, world.Random("pollination") * Math.Tau, i * 0.4).Require(Moth);
                    if (lifecycleEnabled) founder.Write("founderDormant", true);
                }
            }
        }
        if (!lifecycleEnabled) return;
        LocalReintroduction.Schedule(world, previous, state, reintroduce, Moth);
        var existingMoths = world.Entities.Where(e => e.Components.ContainsKey(Moth)).Select(e => e.Require(Moth));
        foreach (var data in existingMoths.Where(data => !data.Values.ContainsKey("bodyMass")))
        {
            MothMetabolism.SetMass(data, MothMetabolism.InitialReserve);
            state.Write("lifeInitialMass", state.Read<double>("lifeInitialMass") + (MothMetabolism.BodyMass + MothMetabolism.InitialReserve));
        }
    }

    private static RuntimeEntity CreateFounder(RuntimeWorld world, Position position)
    {
        var moth = CreateMoth(world, position, 0, 0);
        MothMetabolism.SetMass(moth.Require(Moth), MothMetabolism.InitialReserve);
        var state = world.State("pollination");
        state.Write("lifeInitialMass", state.Read<double>("lifeInitialMass") + MothMetabolism.BodyMass + MothMetabolism.InitialReserve);
        GardenEvolution.Moth(world, moth);
        return moth;
    }

    private static RuntimeEntity CreateMoth(RuntimeWorld world, Position position, double heading, double rest)
    {
        var moth = world.CreateEntity(position);
        var data = new ComponentData { Version = 2 };
        moth.Components[Moth] = data;
        data.Write("target", 0L);
        data.Write("lastFlower", 0L);
        data.Write("cargo", 0.0);
        data.Write("restInSeconds", rest);
        data.Write("heading", heading);
        moth.Components["vision.appearance"] = new();
        moth.Require("vision.appearance").Write("type", "vision.appearance.moth.v1");
        moth.Require("vision.appearance").Write("diameter", 1.5);
        return moth;
    }

    private static IEnumerable<KeyValuePair<string, double>> MeasureLifecycle(RuntimeFrame frame)
    {
        var state = frame.ModuleState["pollination"];
        var moths = frame.Entities.Where(e => e.Components.ContainsKey(Moth)).Select(e => e.Components[Moth]).ToArray();
        return [
            KeyValuePair.Create("lifeInitialMass", state.Read<double>("lifeInitialMass")),
            KeyValuePair.Create("births", (double)state.Read<long>("births")),
            KeyValuePair.Create("deaths", (double)state.Read<long>("deaths")),
            KeyValuePair.Create("reintroductionMass", state.Read<double>("reintroductionMass")),
            KeyValuePair.Create("dormantFounders", (double)moths.Count(moth => moth.Read<bool>("founderDormant"))),
            KeyValuePair.Create("liveBodyMass", moths.Sum(moth => moth.Read<double>("bodyMass"))),
            KeyValuePair.Create("liveReserve", moths.Sum(moth => moth.Read<double>("reserve"))),
            KeyValuePair.Create("cargoConsumed", state.Read<double>("cargoConsumed")),
            KeyValuePair.Create("cargoReleased", state.Read<double>("cargoReleased")),
            KeyValuePair.Create("metabolicWaste", state.Read<double>("metabolicWaste")),
            KeyValuePair.Create("deadMothMass", state.Read<double>("deadMothMass")),
            KeyValuePair.Create("externalizedMatter", state.Read<double>("externalizedMatter"))
        ];
    }

    private void Update(RuntimeWorld world)
    {
        double dt = world.Options.TimeStep;
        var state = world.State("pollination");
        var metabolism = lifecycleEnabled ? new MothMetabolism(world, state, maintenancePerSecond) : null;
        var plants = world.Entities.Where(e => e.Components.ContainsKey("flora.plant")).ToArray();
        bool hasMatureFlower = lifecycleEnabled && plants.Any(plant => plant.Require("flora.plant").Read<double>("biomass") >= pickupBiomass);
        int searchingMoths = 0;
        foreach (var plant in plants)
            plant.Require(Bloom).Write("glow", plant.Require(Bloom).Read<double>("glow") * Math.Exp(-dt / 8));
        foreach (var moth in world.Entities.Where(e => e.Components.ContainsKey(Moth)).ToArray())
        {
            var data = moth.Require(Moth);
            var genome = GardenEvolution.Moth(world, moth);
            // Only a fresh world's one-time founders can wait for the first mature flowers.
            if (lifecycleEnabled && data.Read<bool>("founderDormant"))
            {
                if (!hasMatureFlower) continue;
                data.Values.Remove("founderDormant");
            }
            if (metabolism is not null && !metabolism.Maintain(moth, data, dt)) continue;
            double flightSpeed = FlightSpeed * (genome?.Value("wing.area", 1) ?? 1) *
                EvolutionData.PhysicalEffect(moth, world, p => p.Lift);
            double cargo = data.Read<double>("cargo");
            double rest = Math.Max(0, data.Read<double>("restInSeconds") - dt);
            data.Write("restInSeconds", rest);
            if (rest > 0 || (!localNavigation && plants.Length == 0)) continue;
            var target = localNavigation
                ? MothNavigation.FindTarget(world, moth, data, plants, cargo, pickupBiomass)
                : plants.FirstOrDefault(e => e.Id == data.Read<long>("target"));
            if (localNavigation && target is null && cargo > 0 && genome is not null &&
                genome.Value("food.allocation") > .5)
            {
                metabolism!.UseRemainingCargo(data);
                cargo = data.Read<double>("cargo");
                target = MothNavigation.FindTarget(world, moth, data, plants, cargo, pickupBiomass);
            }
            if (localNavigation && target is null)
            {
                data.Write("target", 0L);
                double searched = metabolism!.FundFlight(moth.Position, data, flightSpeed * dt);
                MothNavigation.Search(world, moth, data, searched);
                MothNavigation.RecordFlight(state, searched, searching: true);
                if (searched > 0) searchingMoths++;
                continue;
            }
            if (target is null)
            {
                long last = data.Read<long>("lastFlower");
                var candidates = plants.Where(e => plants.Length == 1 || e.Id != last).ToArray();
                target = candidates.MinBy(e => (cargo > 0 ? e.Require("flora.plant").Read<double>("biomass") : -e.Require("flora.plant").Read<double>("biomass"))
                    + e.Position.DistanceTo(moth.Position) * 0.001 + world.Random("pollination") * 0.04)!;
                data.Write("target", target.Id);
            }
            if (localNavigation) data.Write("target", target.Id);
            double distance = moth.Position.DistanceTo(target.Position);
            double heading = Math.Atan2(target.Position.Y - moth.Position.Y, target.Position.X - moth.Position.X);
            data.Write("heading", heading);
            double travel = Math.Min(distance, flightSpeed * dt);
            if (localNavigation)
            {
                travel = metabolism!.FundFlight(moth.Position, data, travel);
                MothNavigation.RecordFlight(state, travel, searching: false);
            }
            moth.Position = new(moth.Position.X + Math.Cos(heading) * travel, moth.Position.Y + Math.Sin(heading) * travel);
            if (distance - travel > VisitRadius) continue;
            var plantData = target.Require("flora.plant");
            double biomass = plantData.Read<double>("biomass");
            state.Write("visits", state.Read<long>("visits") + 1);
            double added = biomass < MothNavigation.DepositBelow ? Math.Min(cargo, 1 - biomass) : 0;
            if (added > 0)
            {
                plantData.Write("biomass", biomass + added);
                data.Write("cargo", cargo - added);
                state.Write("fertilizations", state.Read<long>("fertilizations") + 1);
                state.Write("recoveryAdded", state.Read<double>("recoveryAdded") + added);
                state.Write("cargoDeposited", state.Read<double>("cargoDeposited") + added);
                var bloom = target.Require(Bloom);
                bloom.Write("glow", 1.0);
                bloom.Write("lastDepositAt", world.Time);
                bloom.Write("lastDepositMass", added);
            }
            else if (cargo == 0 && biomass >= pickupBiomass && target.Require(Bloom).Read<double>("nextPickupAt") <= world.Time)
            {
                double remaining = biomass - pickupMass;
                if (recoverySeconds > 0) target.Require(Bloom).Write("nextPickupAt", world.Time + recoverySeconds);
                double collected = biomass - remaining;
                plantData.Write("biomass", remaining);
                data.Write("cargo", collected);
                state.Write("cargoCollected", state.Read<double>("cargoCollected") + collected);
                metabolism?.EatFromPickup(data, genome?.Value("food.allocation", .35));
                target.Require(Bloom).Write("glow", 0.5);
            }
            data.Write("lastFlower", target.Id); data.Write("target", 0L); data.Write("restInSeconds", 2.5);
            if (metabolism?.ReadyForOffspring(data) == true)
            {
                var evolution = world.Service<IEvolution>();
                var inherited = evolution is not null && genome is not null ?
                    evolution.Inherit(world, genome, null, moth.Position) : null;
                double extra = inherited is not null ? GardenEvolution.AdditionalContribution(genome!,
                    data.Read<double>("reserve") - MothMetabolism.BodyMass - MothMetabolism.OffspringReserve,
                    GardenEvolution.AdditionalDemand(inherited.Genome, genome!, MothMetabolism.BodyMass)) : 0;
                metabolism.ProvisionOffspring(data, extra);
                var child = CreateMoth(world, moth.Position, heading, 2.5);
                MothMetabolism.SetMass(child.Require(Moth), MothMetabolism.OffspringReserve);
                child.Require(Moth).Write("bodyMass", MothMetabolism.BodyMass + extra);
                if (inherited is not null) evolution!.Birth(world, child, inherited);
            }
        }
        if (localNavigation) state.Write("searchingMoths", searchingMoths);
        metabolism?.Commit();
    }
}
