using ArtificialLife.Core;

namespace ArtificialLife.Modules.Garden;

internal sealed class BoarLifecycle(RuntimeWorld world, ComponentData ledger, Action<Position, double> deposit)
{
    internal const string Component = "grazing.boar-life";
    private const string Boar = "wildlife.boar", Appearance = "vision.appearance", Stream = "grazing";
    private const double Gestation = 240, Weaning = 180, FirstGrazing = 60, Maturity = 840;
    private const double AdultMass = 0.75, FounderReserve = 2.4, GestationMass = 1.0, MateRadius = 24, ContactRadius = 3;
    private double Dt => world.Options.TimeStep;

    internal static void Install(RuntimeWorld world, ComponentData ledger)
    {
        if (ledger.Read<bool>("lifecycleInstalled")) return;
        var founders = world.Entities.Where(e => e.Components.ContainsKey(Boar)).OrderBy(e => e.Id).ToList();
        if (founders.Count == 1)
        {
            var original = founders[0];
            var at = original.Position;
            double offset = at.X <= world.Options.Width / 2 ? 2 : -2;
            founders.Add(CreateBoar(world, new(Math.Clamp(at.X + offset, 0, world.Options.Width), at.Y), original));
            ledger.Write("founderArrivals", 1L);
        }

        for (int i = 0; i < founders.Count; i++)
        {
            var founder = founders[i];
            double[] genes = [0.55, 0.70, 0.2, 0.65];
            if (i % 2 == 1) genes = [0.40, 0.85, 0.35, 0.90];
            AddLife(world, founder, female: i % 2 == 0, genes, AdultMass, FounderReserve, Maturity, 0, 0, 0);
        }
        ledger.Write("founderMass", founders.Count * (AdultMass + FounderReserve));
        ledger.Write("founders", (long)founders.Count);
        ledger.Write("lifecycleInstalled", true);
    }

    private static RuntimeEntity CreateBoar(RuntimeWorld world, Position position, RuntimeEntity model)
    {
        var animal = world.CreateEntity(position);
        var boar = new ComponentData();
        animal.Components.Add(Boar, boar);
        double heading = world.Random(Stream) * Math.Tau;
        boar.Write("heading", heading);
        boar.Write("targetHeading", heading);
        boar.Write("nextTurnAt", world.Time);
        var appearance = model.Require(Appearance).Copy();
        if (model.Components.TryGetValue(Component, out var life))
            appearance.Write("diameter", life.Read<double>("adultDiameter"));
        animal.Components.Add(Appearance, appearance);
        return animal;
    }

    private static void AddLife(RuntimeWorld world, RuntimeEntity animal, bool female, double[] genes,
        double mass, double reserve, double age, long mother, long father, int generation)
    {
        var life = new ComponentData();
        animal.Components.Add(Component, life);
        life.Write("female", female);
        life.Write("genes", genes);
        life.Write("bornAt", world.Time - age);
        life.Write("diesAt", world.Time - age + 4800 + 1200 * world.Random(Stream));
        life.Write("bodyMass", mass);
        life.Write("energy", reserve);
        life.Write("mother", mother);
        life.Write("father", father);
        life.Write("generation", generation);
        life.Write("mature", age >= Maturity);
        var appearance = animal.Require(Appearance);
        life.Write("adultDiameter", appearance.Read<double>("diameter", 4));
        animal.Require(Boar).Write("pace", 1.0);
        Resize(animal, life);
    }

    internal static double BodyScale(ComponentData life) => Math.Clamp(Math.Sqrt(life.Read<double>("bodyMass") / AdultMass), 0.25, 1);
    private static double Capacity(ComponentData life) => 0.8 + 1.6 * BodyScale(life);
    internal static double Hunger(ComponentData life) => Math.Clamp(1 - life.Read<double>("energy") / Capacity(life), 0, 1);
    internal static bool WantsFood(ComponentData life) => Hunger(life) >= 0.35 ||
        (NeedsFirstMeal(life) && Hunger(life) >= 0.05);
    internal static bool CanGraze(RuntimeWorld world, ComponentData life) => Age(world, life) >= FirstGrazing;
    internal static void RequireMovement(RuntimeEntity animal, long age)
    {
        if (animal.Require(Boar).Read<long>("movementAge", -1) != age)
            throw new InvalidDataException("Boar lifecycle requires a wildlife package with controlled movement. Upgrade both packages together.");
    }

    private static double Age(RuntimeWorld world, ComponentData life) => world.Time - life.Read<double>("bornAt");
    private static bool NeedsFirstMeal(ComponentData life) => life.Read<int>("generation") == 0 && !life.Read<bool>("hasFed");

    private static void Resize(RuntimeEntity animal, ComponentData life)
    {
        double scale = BodyScale(life);
        animal.Require(Boar).Write("bodyScale", scale);
        animal.Require(Appearance).Write("diameter", scale * life.Read<double>("adultDiameter"));
    }

    internal double Assimilate(ComponentData life, double food)
    {
        double energy = life.Read<double>("energy");
        double assimilated = Math.Min(food, Math.Max(0, Capacity(life) - energy));
        life.Write("energy", energy + assimilated);
        if (assimilated > 0 && NeedsFirstMeal(life)) life.Write("hasFed", true);
        Add("assimilatedMass", assimilated);
        return assimilated;
    }

    internal void Update(RuntimeEntity[] plants)
    {
        var animals = world.Entities.Where(e => e.Components.ContainsKey(Component)).OrderBy(e => e.Id).ToArray();
        // Nursing can keep the young alive on the same step they exhaust their own reserves.
        var byId = animals.ToDictionary(e => e.Id);
        var families = animals.Where(e => Age(world, e.Require(Component)) < Weaning)
            .ToLookup(e => e.Require(Component).Read<long>("mother"));
        foreach (var mother in animals)
            Nurse(mother, families[mother.Id]);

        foreach (var animal in animals)
            Maintain(animal, byId);

        var candidates = byId.Values.Where(e => Ready(e.Require(Component))).ToArray();
        var choices = candidates.ToDictionary(e => e.Id, e => ChooseMate(e, candidates));
        foreach (var animal in byId.Values)
        {
            var life = animal.Require(Component);
            if (IsPregnant(life) && world.Time >= life.Read<double>("dueAt"))
                Deliver(animal, life);
            else if (life.Read<bool>("female") && choices.GetValueOrDefault(animal.Id) is { } mate &&
                choices[mate.Id]?.Id == animal.Id && animal.Position.DistanceTo(mate.Position) <= ContactRadius)
                Conceive(life, mate);
        }

        foreach (var animal in byId.Values)
        {
            var life = animal.Require(Component);
            var mate = Ready(life) ? choices.GetValueOrDefault(animal.Id) : null;
            if (mate is not null && (!Ready(mate.Require(Component)) || choices[mate.Id]?.Id != animal.Id)) mate = null;
            Steer(animal, life, byId.GetValueOrDefault(life.Read<long>("mother")),
                families[animal.Id].Where(child => byId.ContainsKey(child.Id)), mate, plants);
        }
    }

    private void Maintain(RuntimeEntity animal, Dictionary<long, RuntimeEntity> living)
    {
        var life = animal.Require(Component);
        double mass = life.Read<double>("bodyMass");
        double energy = life.Read<double>("energy");
        double traveled = animal.Require(Boar).Read<double>("distanceTraveled");
        double upkeep = (0.001 + 0.0016 * BodyScale(life)) * Dt;
        double travelCost = Math.Min(Math.Max(0, energy - upkeep), 0.0012 * traveled);
        double cost = Math.Min(energy, upkeep) + travelCost;
        if (life.Read<bool>("searching") && traveled > 0)
        {
            Add("searchTravel", traveled);
            Add("searchCost", travelCost);
        }
        energy -= cost;
        Return(animal.Position, cost);
        bool old = world.Time >= life.Read<double>("diesAt");
        if (energy <= 0 || old)
        {
            Return(animal.Position, mass + energy + (IsPregnant(life) ? GestationMass : 0));
            // The old grazing ledger still owns the undigested load.
            if (animal.Components.TryGetValue("grazing.animal", out var grazer))
            {
                double load = grazer.Read<double>("reserveMass");
                if (load > 0) ReleaseLoad(animal.Position, load);
            }
            if (IsPregnant(life)) Count("lostPregnancies");
            Count(old ? "ageDeaths" : "starvationDeaths");
            if (!life.Read<bool>("mature")) Count("juvenileDeaths");
            living.Remove(animal.Id);
            world.Entities.Remove(animal);
            return;
        }

        double growth = Math.Min(AdultMass - mass, Math.Min(0.0015 * Dt, Math.Max(0, energy - 0.14)));
        if (growth > 0)
        {
            life.Write("bodyMass", mass + growth);
            energy -= growth;
            Resize(animal, life);
        }
        life.Write("energy", energy);
        if (!life.Read<bool>("mature") && Age(world, life) >= Maturity && mass + growth >= 0.65)
        {
            life.Write("mature", true);
            Count("reachedMaturity");
            foreach (long parentId in new[] { life.Read<long>("mother"), life.Read<long>("father") })
                if (living.TryGetValue(parentId, out var parent))
                {
                    var data = parent.Require(Component);
                    data.Write("matureOffspring", data.Read<long>("matureOffspring") + 1);
                }
        }
    }

    private void Nurse(RuntimeEntity mother, IEnumerable<RuntimeEntity> young)
    {
        var life = mother.Require(Component);
        if (world.Time >= life.Read<double>("diesAt")) return;
        var nearby = young.Where(e => e.Position.DistanceTo(mother.Position) <= ContactRadius).ToArray();
        if (nearby.Length == 0) return;
        double energy = life.Read<double>("energy");
        double share = Math.Min(0.006 * Dt, Math.Max(0, energy - 0.20)) / nearby.Length;
        foreach (var child in nearby)
        {
            var data = child.Require(Component);
            double reserve = data.Read<double>("energy");
            double milk = Math.Min(share, Math.Max(0, Capacity(data) - reserve));
            if (milk <= 0) continue;
            data.Write("energy", reserve + milk);
            energy -= milk;
            Add("nursedMass", milk);
        }
        life.Write("energy", energy);
    }

    private bool Ready(ComponentData life)
    {
        bool female = life.Read<bool>("female");
        return life.Read<bool>("mature") && !NeedsFirstMeal(life) && !IsPregnant(life) &&
            world.Time >= life.Read<double>("mateAfter") && life.Read<double>("energy") >= (female ? 1.45 : 0.9);
    }

    private static bool IsPregnant(ComponentData life) => life.Values.ContainsKey("dueAt");

    private static RuntimeEntity? ChooseMate(RuntimeEntity animal, RuntimeEntity[] candidates)
    {
        var life = animal.Require(Component);
        return candidates.Where(e => e.Require(Component).Read<bool>("female") != life.Read<bool>("female") &&
                animal.Position.DistanceTo(e.Position) <= MateRadius)
            .MinBy(e => (CloseKin(animal, e), animal.Position.DistanceTo(e.Position), e.Id));
    }

    private static bool CloseKin(RuntimeEntity first, RuntimeEntity second)
    {
        var a = first.Require(Component);
        var b = second.Require(Component);
        long am = a.Read<long>("mother"), af = a.Read<long>("father");
        long bm = b.Read<long>("mother"), bf = b.Read<long>("father");
        return am == second.Id || af == second.Id || bm == first.Id || bf == first.Id ||
            (am != 0 && am == bm) || (af != 0 && af == bf);
    }

    private void Conceive(ComponentData mother, RuntimeEntity mate)
    {
        var father = mate.Require(Component);
        double[] maternal = mother.Read<double[]>("genes"), paternal = father.Read<double[]>("genes");
        int size = 2 + (int)Math.Round(2 * (maternal[0] + maternal[1]), MidpointRounding.AwayFromZero);
        var litter = new double[size * 5];
        for (int i = 0; i < litter.Length; i += 5)
        {
            litter[i] = world.Random(Stream) < 0.5 ? 0 : 1;
            litter[i + 1] = Inherit(maternal, 0);
            litter[i + 2] = Inherit(paternal, 0);
            litter[i + 3] = Inherit(maternal, 2);
            litter[i + 4] = Inherit(paternal, 2);
        }
        mother.Write("litter", litter);
        mother.Write("dueAt", world.Time + Gestation);
        mother.Write("litterFather", mate.Id);
        mother.Write("litterGeneration", 1 + Math.Max(mother.Read<int>("generation"), father.Read<int>("generation")));
        mother.Write("energy", mother.Read<double>("energy") - GestationMass);
        father.Write("mateAfter", world.Time + 30);
        Count("conceptions");
    }

    private double Inherit(double[] genes, int offset)
    {
        double allele = genes[offset + (world.Random(Stream) < 0.5 ? 0 : 1)];
        if (world.Random(Stream) < 0.05)
            allele += (2 * world.Random(Stream) - 1) * 0.15;
        return Math.Clamp(allele, 0, 1);
    }

    private void Deliver(RuntimeEntity mother, ComponentData life)
    {
        var litter = life.Read<double[]>("litter");
        int generation = life.Read<int>("litterGeneration");
        double massPerChild = GestationMass / (litter.Length / 5);
        for (int i = 0; i < litter.Length; i += 5)
        {
            var child = CreateBoar(world, mother.Position, mother);
            AddLife(world, child, litter[i] == 1, litter[(i + 1)..(i + 5)], massPerChild * 0.4,
                massPerChild * 0.6, 0, mother.Id, life.Read<long>("litterFather"), generation);
            Count("births");
        }
        if (generation > ledger.Read<int>("maxGeneration"))
            ledger.Write("maxGeneration", generation);
        life.Write("mateAfter", world.Time + Weaning);
        foreach (string field in new[] { "dueAt", "litter", "litterFather", "litterGeneration" })
            life.Values.Remove(field);
    }

    private void Steer(RuntimeEntity animal, ComponentData life, RuntimeEntity? mother,
        IEnumerable<RuntimeEntity> young, RuntimeEntity? mate, RuntimeEntity[] plants)
    {
        var movement = animal.Require(Boar);
        movement.Values.Remove("steeringHeading");
        double age = Age(world, life);
        double pace = age < Weaning ? 0.85 : 1;
        bool urgent = life.Read<double>("energy") < 0.70;
        var food = CanGraze(world, life) && WantsFood(life)
            ? RuntimeGrazing.FindFood(animal, plants) : null;
        var lagging = young.MaxBy(e => e.Position.DistanceTo(animal.Position));
        if (lagging is not null && lagging.Position.DistanceTo(animal.Position) > ContactRadius)
            pace = 0.35;

        bool searching = false;
        if (age < Weaning && mother is not null && (!urgent || food is null))
            Aim(mother, 2);
        else if (urgent && food is not null)
            Aim(food, 3.5);
        else if (mate is not null)
            Aim(mate, 2.5);
        else if (food is not null)
            Aim(food, 3.5);
        else
            searching = Search();
        movement.Write("pace", pace);
        life.Write("searching", searching);

        void Aim(RuntimeEntity target, double stopWithin)
        {
            if (target.Position.DistanceTo(animal.Position) <= stopWithin)
                pace = 0;
            else
                movement.Write("steeringHeading", Math.Atan2(target.Position.Y - animal.Position.Y,
                    target.Position.X - animal.Position.X));
            life.Write("searchDistance", 0.0);
            life.Values.Remove("restUntil");
        }

        bool Search()
        {
            if (world.Time < life.Read<double>("restUntil"))
            {
                pace = 0;
                return false;
            }
            double[] genes = life.Read<double[]>("genes");
            double range = 6 + 17 * (genes[2] + genes[3]);
            bool continued = life.Read<bool>("searching");
            double distance = life.Read<double>("searchDistance") + (continued
                ? movement.Read<double>("distanceTraveled") : 0);
            if (distance >= range)
            {
                life.Write("restUntil", world.Time + 12);
                life.Write("searchDistance", 0.0);
                pace = 0;
                return false;
            }
            life.Write("searchDistance", distance);
            double heading = continued ? movement.Read<double>("targetHeading") : world.Random(Stream) * Math.Tau;
            movement.Write("steeringHeading", heading);
            return true;
        }
    }

    private void Return(Position position, double mass)
    {
        if (mass <= 0) return;
        if (world.ModuleState.ContainsKey(RuntimeSoil.Id))
        {
            deposit(position, mass);
            Add("lifecycleReturnedMass", mass);
        }
        else Add("lifecycleExternalizedMass", mass);
    }

    private void ReleaseLoad(Position position, double mass)
    {
        if (world.ModuleState.ContainsKey(RuntimeSoil.Id))
        {
            deposit(position, mass);
            Add("returnedMass", mass);
        }
        else Add("externalizedMass", mass);
    }

    private void Count(string key) => ledger.Write(key, ledger.Read<long>(key) + 1);
    private void Add(string key, double mass)
    {
        if (mass > 0) ledger.Write(key, ledger.Read<double>(key) + mass);
    }

    internal static IEnumerable<KeyValuePair<string, double>> Measure(RuntimeFrame frame)
    {
        var state = frame.ModuleState[Stream];
        var population = frame.Entities.Where(e => e.Components.ContainsKey(Component)).ToArray();
        var lives = population.Select(e => e.Components[Component]).ToArray();
        foreach (string key in new[] { "founders", "founderArrivals", "conceptions", "births", "ageDeaths",
            "starvationDeaths", "juvenileDeaths", "lostPregnancies", "reachedMaturity", "maxGeneration",
            "founderMass", "assimilatedMass", "nursedMass", "lifecycleReturnedMass", "lifecycleExternalizedMass",
            "searchTravel", "searchCost" })
            yield return KeyValuePair.Create(key, state.Read<double>(key));
        int pregnancies = lives.Count(life => life.Values.ContainsKey("dueAt"));
        double matured = state.Read<long>("reachedMaturity"), deadYoung = state.Read<long>("juvenileDeaths");
        yield return KeyValuePair.Create("boars", (double)lives.Length);
        yield return KeyValuePair.Create("juveniles", (double)lives.Count(life => !life.Read<bool>("mature")));
        yield return KeyValuePair.Create("pregnancies", (double)pregnancies);
        yield return KeyValuePair.Create("juvenileMaturationRate", matured + deadYoung > 0 ? matured / (matured + deadYoung) : 0);
        yield return KeyValuePair.Create("liveBoarMass", pregnancies * GestationMass +
            lives.Sum(life => life.Read<double>("bodyMass") + life.Read<double>("energy")));
        foreach (var family in lives.Where(life => life.Read<bool>("mature") && life.Read<long>("mother") != 0)
            .GroupBy(life => (Mother: life.Read<long>("mother"), Father: life.Read<long>("father"))))
            yield return KeyValuePair.Create($"family:{family.Key.Mother}:{family.Key.Father}:liveAdults", (double)family.Count());
    }
}
