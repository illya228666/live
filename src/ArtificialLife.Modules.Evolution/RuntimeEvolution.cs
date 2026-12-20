using System.Text.Json;
using ArtificialLife.Core;

namespace ArtificialLife.Modules.Evolution;

public sealed class RuntimeEvolution : IRuntimeModule, IEvolution
{
    private const string Id = "evolution";
    private double probability, threshold, hiddenWeight;
    private int columns, rows;
    private IPopulationResolver resolver = new FixedRegions(4, 4);
    private EvolutionIntervention[] configuredInterventions = [];

    public void Register(ModuleBuilder builder)
    {
        probability = builder.Settings.Number("mutationProbability", 0.08);
        threshold = builder.Settings.Number("branchThreshold", 0.18);
        hiddenWeight = builder.Settings.Number("hiddenWeight", 0.25);
        columns = builder.Settings.Integer("populationColumns", 4);
        rows = builder.Settings.Integer("populationRows", 4);
        resolver = new FixedRegions(columns, rows);
        if (builder.Manifest.Settings.TryGetProperty("interventions", out var commands))
            configuredInterventions = commands.Deserialize<EvolutionIntervention[]>(new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? [];
        if (probability is < 0 or > 1 || threshold is <= 0 or > 1 || hiddenWeight is <= 0 or >= 1 ||
            !double.IsFinite(probability + threshold + hiddenWeight) || columns < 1 || rows < 1)
            throw new InvalidDataException("Invalid evolution settings.");
        builder.Provide<IEvolution>(this);
        builder.PhysicalParts.Add(new("hook", "Крючок", "hook", "#b8a47a", Hook: 1));
        builder.PhysicalParts.Add(new("fibre", "Волокно", "fibre", "#d0b592", Fibres: 1));
        builder.Components.Add(new(EvolutionData.Component, 1, (_, _) => false, (_, _, _) => { }));
        builder.Components.Add(new(EvolutionData.PendingComponent, 1, (_, _) => false, (_, _, _) => { }));
        builder.Finalizers.Add(ApplyInterventions);
        builder.Finalizers.Add(BodyContacts.Advance);
        builder.Finalizers.Add(Census);
    }

    public void Migrate(RuntimeWorld world, ModuleManifest? previous)
    {
        var state = world.State(Id);
        state.Write("columns", columns);
        state.Write("rows", rows);
    }

    public Genome Founder(RuntimeWorld world, RuntimeEntity entity, Genome initial)
    {
        var state = world.State(Id);
        long branch = state.Read<long>("root:" + initial.Species);
        if (branch == 0)
        {
            branch = Found(world, initial, []);
            state.Write("root:" + initial.Species, branch);
        }
        var genome = initial with { Branch = branch };
        EvolutionData.Write(entity, genome);
        InitializeBody(world, entity, genome);
        return genome;
    }

    public EvolutionOffspring Inherit(RuntimeWorld world, Genome first, Genome? second, Position position)
    {
        if (second is not null && second.Species != first.Species)
            throw new InvalidDataException("Parents belong to different species.");
        long[] parents = second is null || first.Branch == second.Branch ? [first.Branch] :
            new[] { first.Branch, second.Branch }.Order().ToArray();
        var mutations = new List<long>();
        var genes = new List<Gene>();
        double stability = Math.Max(0, first.Value("mutation.stability", 1));
        if (second is not null) stability = (stability + Math.Max(0, second.Value("mutation.stability", 1))) / 2;
        double susceptibility = Math.Max(0, 2 - stability);
        double environment = 1;
        foreach (var influence in world.Service<MutationEnvironment>()?.Influences ?? [])
            environment *= Math.Max(0, influence.Evaluate(world, position));
        foreach (var state in world.ModuleState.OrderBy(p => p.Key, StringComparer.Ordinal))
            if (state.Value.Values.ContainsKey("mutationMultiplier"))
                environment *= Math.Max(0, state.Value.Read<double>("mutationMultiplier", 1));
        foreach (var gene in first.Genes.OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            double a = second is null ? gene.First : Pick(world, gene);
            double b = second is null ? gene.Second : Pick(world, second.Gene(gene.Key));
            a = Mutate(gene, a, 1);
            b = Mutate(gene, b, 2);
            genes.Add(gene with { First = a, Second = b });
        }
        var parts = InheritParts(world, first, second, chance: Math.Clamp(probability * susceptibility * environment, 0, 1),
            (key, before, after, beforePart, afterPart) => mutations.Add(Record(world, "mutation", first.Species, parents,
                key, before, after, beforePart: beforePart, afterPart: afterPart)));
        var genome = new Genome(first.Species, [.. genes], Parts: parts, NominalMass: first.NominalMass);
        var ranked = parents.Select(id => (Id: id, Distance: Distance(genome, Branch(world, id).Reference)))
            .OrderBy(x => x.Distance).ThenBy(x => x.Id).ToArray();
        bool newBranch = ranked.All(r => r.Distance >= threshold);
        long selected = ranked[0].Id;
        if (!newBranch && ranked.Length == 2 && ranked[0].Distance == ranked[1].Distance && world.Random(Id) < .5)
            selected = ranked[1].Id;
        return new(genome with { Branch = selected }, parents, newBranch, [.. mutations]);

        double Mutate(Gene gene, double value, int copy)
        {
            double chance = Math.Clamp(probability * gene.MutationFactor * susceptibility * environment, 0, 1);
            if (world.Random(Id) >= chance) return value;
            double next = Math.Clamp(value + (2 * world.Random(Id) - 1) * gene.MutationStep, gene.Minimum, gene.Maximum);
            if (next != value) mutations.Add(Record(world, "mutation", first.Species, parents, gene.Key + ".copy" + copy, value, next));
            return next;
        }
    }

    public Genome Birth(RuntimeWorld world, RuntimeEntity child, EvolutionOffspring offspring)
    {
        var genome = offspring.Genome;
        var next = Commands(world).FirstOrDefault(c => c.Mode == "next-offspring" &&
            (c.Species is null || c.Species == genome.Species) &&
            (c.Branch is null || offspring.Parents.Contains(c.Branch.Value)) && !Done(world, c));
        if (next is not null)
        {
            long intervention = Record(world, "intervention", genome.Species, offspring.Parents, next.Part, 0, 1);
            genome = Grant(world, child, genome, next, intervention);
            var distances = offspring.Parents.Select(id => (Id: id, Distance: Distance(genome, Branch(world, id).Reference)))
                .OrderBy(x => x.Distance).ThenBy(x => x.Id).ToArray();
            var selected = distances[0];
            if (distances.Length == 2 && selected.Distance == distances[1].Distance && world.Random(Id) < .5)
                selected = distances[1];
            genome = genome with { Branch = selected.Id };
            offspring = offspring with { Genome = genome, FormsBranch = distances.All(d => d.Distance >= threshold),
                Mutations = [.. offspring.Mutations, intervention] };
            MarkDone(world, next);
        }
        if (offspring.FormsBranch)
        {
            long branch = Found(world, genome, offspring.Parents);
            genome = genome with { Branch = branch };
            foreach (long mutation in offspring.Mutations)
                LinkMutation(world, genome.Species, branch, mutation);
        }
        EvolutionData.Write(child, genome);
        InitializeBody(world, child, genome);
        return genome;
    }

    private IEnumerable<EvolutionIntervention> Commands(RuntimeWorld world) =>
        configuredInterventions.Concat(world.Service<InterventionCatalogue>()?.Commands ?? [])
            .OrderBy(c => c.Id, StringComparer.Ordinal);

    private static bool Done(RuntimeWorld world, EvolutionIntervention command) => world.State(Id).Read<bool>("done:" + command.Id);
    private static void MarkDone(RuntimeWorld world, EvolutionIntervention command) => world.State(Id).Write("done:" + command.Id, true);

    private void ApplyInterventions(RuntimeWorld world)
    {
        foreach (var command in Commands(world).Where(c => c.Mode != "next-offspring" && !Done(world, c)))
        {
            var factories = world.Service<OrganismCatalogue>()?.Factories ?? [];
            var recipients = world.Entities.Where(e => EvolutionData.Read(e) is { } genome &&
                (command.Species is null || command.Species == genome.Species) &&
                (command.Branch is null || command.Branch == genome.Branch) &&
                (command.Mode switch
                {
                    "individual" or "group" => command.Recipients?.Contains(e.Id) == true,
                    "subspecies" => command.Branch is not null,
                    "species" => command.Species is not null,
                    "founder" => false,
                    _ => throw new InvalidDataException("Unknown intervention mode.")
                })).OrderBy(e => e.Id).ToList();
            if (command.Mode == "individual" && recipients.Count > 1) recipients.RemoveRange(1, recipients.Count - 1);
            if (command.Mode == "founder")
            {
                var factory = factories.Single(f => f.Species == command.Species);
                var position = new Position(command.X, command.Y);
                if (!world.Contains(position)) throw new InvalidDataException("Intervention founder is outside the world.");
                recipients.Add(factory.Create(world, position));
            }
            if (recipients.Count == 0) continue;
            var origins = recipients.Select(e => EvolutionData.Read(e)!.Branch).Distinct().Order().ToArray();
            long eventId = Record(world, "intervention", command.Species ?? "Несколько видов", origins, command.Part, 0, recipients.Count);
            var founded = new Dictionary<string, long>(StringComparer.Ordinal);
            foreach (var entity in recipients)
            {
                var before = EvolutionData.Read(entity)!;
                var after = Grant(world, entity, before, command, eventId);
                if (command.Mode == "founder" || Distance(after, Branch(world, before.Branch).Reference) >= threshold)
                {
                    string key = JsonSerializer.Serialize(after);
                    if (!founded.TryGetValue(key, out long branch))
                    {
                        branch = Found(world, after, [before.Branch]);
                        founded.Add(key, branch);
                        LinkMutation(world, after.Species, branch, eventId);
                    }
                    after = after with { Branch = branch };
                }
                EvolutionData.Write(entity, after);
                InitializeBody(world, entity, after);
            }
            MarkDone(world, command);
        }
    }

    private static Genome Grant(RuntimeWorld world, RuntimeEntity entity, Genome original, EvolutionIntervention command, long eventId)
    {
        if (world.Service<PartCatalogue>()?.Parts.Any(p => p.Key == command.Part) != true ||
            !double.IsFinite(command.Size + command.Material) || command.Size <= 0 || command.Material < 0)
            throw new InvalidDataException("Invalid intervention part.");
        string? attachment = original.Parts?.FirstOrDefault(p => p.Attachment is null)?.Key;
        var part = new InheritedPart("gift-" + command.Id, command.Part, attachment, command.Size, command.Size);
        var after = original with { Parts = [.. original.Parts ?? [], part] };
        var factory = world.Service<OrganismCatalogue>()?.Factories.SingleOrDefault(f => f.Species == original.Species);
        factory?.AddMaterial(world, entity, command.Material);
        Record(world, "mutation", original.Species, [original.Branch], "gift:" + command.Part, 0, command.Size, eventId, afterPart: part);
        return after;
    }

    private static void InitializeBody(RuntimeWorld world, RuntimeEntity entity, Genome genome)
    {
        var factory = world.Service<OrganismCatalogue>()?.Factories.SingleOrDefault(f => f.Species == genome.Species);
        if (factory?.Mass is { } mass) BodyGrowth.Advance(world, entity, mass(entity), 0);
    }

    public double Distance(Genome a, Genome b)
    {
        double sum = 0;
        var keys = a.Genes.Select(g => g.Key).Union(b.Genes.Select(g => g.Key), StringComparer.Ordinal).ToArray();
        foreach (string key in keys)
        {
            var x = a.Genes.FirstOrDefault(g => g.Key == key);
            var y = b.Genes.FirstOrDefault(g => g.Key == key);
            if (x is null || y is null) { sum++; continue; }
            double range = Math.Max(x.Maximum, y.Maximum) - Math.Min(x.Minimum, y.Minimum);
            if (range == 0) continue;
            double expressed = Math.Abs(x.Expressed - y.Expressed) / range;
            double copies = (Math.Abs(Math.Min(x.First, x.Second) - Math.Min(y.First, y.Second)) +
                Math.Abs(Math.Max(x.First, x.Second) - Math.Max(y.First, y.Second))) / (2 * range);
            sum += Math.Clamp(expressed + hiddenWeight * Math.Max(0, copies - expressed), 0, 1);
        }
        double properties = keys.Length == 0 ? 0 : sum / keys.Length;
        var firstParts = a.Parts ?? [];
        var secondParts = b.Parts ?? [];
        if (firstParts.Length == 0 && secondParts.Length == 0) return properties;
        var matches = MatchParts(firstParts, secondParts);
        int total = firstParts.Length + secondParts.Length - matches.Count;
        double shape = 0, connections = 0;
        var matchedFirst = matches.Select(p => p.First.Key).ToHashSet(StringComparer.Ordinal);
        var matchedSecond = matches.Select(p => p.Second.Key).ToHashSet(StringComparer.Ordinal);
        double composition = firstParts.Where(p => !matchedFirst.Contains(p.Key)).Concat(
            secondParts.Where(p => !matchedSecond.Contains(p.Key))).Sum(p => p.Size > 0 ? 1 : hiddenWeight);
        var mapped = matches.ToDictionary(p => p.First.Key, p => p.Second.Key, StringComparer.Ordinal);
        foreach (var (x, y) in matches)
        {
            shape += Math.Min(1, Math.Abs(x.Size - y.Size) + hiddenWeight *
                Math.Max(0, (Math.Abs(x.First - y.First) + Math.Abs(x.Second - y.Second)) / 2 - Math.Abs(x.Size - y.Size)));
            bool sameAttachment = x.Attachment is null && y.Attachment is null ||
                x.Attachment is not null && mapped.TryGetValue(x.Attachment, out var attached) && attached == y.Attachment;
            connections += sameAttachment ? Math.Min(1, Math.Abs(x.Conductance - y.Conductance)) : 1;
        }
        return (properties + (composition + shape + connections) / total) / 4;
    }

    private static List<(InheritedPart First, InheritedPart Second)> MatchParts(InheritedPart[] first, InheritedPart[] second)
    {
        var candidates = from a in first from b in second where a.Kind == b.Kind
            let sameKey = a.Key == b.Key
            let distance = Math.Abs(a.Size - b.Size) + Math.Abs(a.Conductance - b.Conductance)
            let key1 = string.CompareOrdinal(a.Key, b.Key) <= 0 ? a.Key : b.Key
            let key2 = key1 == a.Key ? b.Key : a.Key
            orderby sameKey descending, distance, key1, key2
            select (First: a, Second: b);
        var result = new List<(InheritedPart, InheritedPart)>();
        var usedFirst = new HashSet<string>(StringComparer.Ordinal);
        var usedSecond = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pair in candidates)
        {
            if (usedFirst.Contains(pair.First.Key) || usedSecond.Contains(pair.Second.Key)) continue;
            usedFirst.Add(pair.First.Key);
            usedSecond.Add(pair.Second.Key);
            result.Add(pair);
        }
        return result;
    }

    private static InheritedPart[] InheritParts(RuntimeWorld world, Genome first, Genome? second, double chance,
        Action<string, double, double, InheritedPart?, InheritedPart?> record)
    {
        var a = first.Parts ?? [];
        var b = second?.Parts ?? [];
        var parts = new List<InheritedPart>();
        foreach (var key in a.Select(p => p.Key).Union(b.Select(p => p.Key), StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            var x = a.FirstOrDefault(p => p.Key == key);
            var y = b.FirstOrDefault(p => p.Key == key);
            var model = x ?? y!;
            var value = second is null ? model : model with
            {
                First = x is null ? 0 : world.Random(Id) < .5 ? x.First : x.Second,
                Second = y is null ? 0 : world.Random(Id) < .5 ? y.First : y.Second
            };
            if (value.First > 0 || value.Second > 0) parts.Add(value);
        }
        if (world.Random(Id) >= chance || world.Service<PartCatalogue>() is not { } catalog)
            return [.. parts];
        var available = catalog.Parts.Where(p => p.Natural).ToArray();
        if (available.Length == 0) return [.. parts];
        int operation = (int)(world.Random(Id) * 6);
        if (parts.Count == 0 || operation == 0)
        {
            var kind = available[(int)(world.Random(Id) * available.Length)];
            var attachment = parts.Count == 0 ? null : parts[(int)(world.Random(Id) * parts.Count)].Key;
            string key = NextKey(world);
            var added = new InheritedPart(key, kind.Key, attachment, .1, 0, Recessive: world.Random(Id) < .25);
            parts.Add(added);
            record("part.add:" + kind.Key, 0, .1, null, added);
        }
        else
        {
            int index = (int)(world.Random(Id) * parts.Count);
            var part = parts[index];
            switch (operation)
            {
                case 1:
                    var copied = part with { Key = NextKey(world) };
                    parts.Add(copied);
                    record("part.copy:" + part.Kind, 0, part.Size, null, copied);
                    break;
                case 2:
                    parts.RemoveAt(index);
                    record("part.remove:" + part.Kind, part.Size, 0, part, null);
                    break;
                case 3:
                    double size = Math.Clamp(part.First + (world.Random(Id) - .5) * .2, 0, 2);
                    parts[index] = part with { First = size };
                    if (size != part.First) record("part.size:" + part.Kind, part.First, size, part, parts[index]);
                    break;
                case 4:
                    double conductance = Math.Clamp(part.Conductance + (world.Random(Id) - .5) * .4, 0, 2);
                    parts[index] = part with { Conductance = conductance };
                    if (conductance != part.Conductance) record("part.connection:" + part.Kind, part.Conductance, conductance, part, parts[index]);
                    break;
                case 5:
                    var candidates = parts.Where(p => p.Key != part.Key).ToArray();
                    string? attachment = candidates.Length == 0 || world.Random(Id) < .25 ? null :
                        candidates[(int)(world.Random(Id) * candidates.Length)].Key;
                    parts[index] = part with { Attachment = attachment };
                    if (attachment != part.Attachment) record("part.attachment:" + part.Kind, 0, 0, part, parts[index]);
                    break;
            }
        }
        return [.. parts];
    }

    private static string NextKey(RuntimeWorld world)
    {
        var state = world.State(Id);
        long id = state.Read<long>("nextPart") + 1;
        state.Write("nextPart", id);
        return "part-" + id;
    }

    public BodyDevelopment Develop(RuntimeWorld world, RuntimeEntity entity, double mass, double availableEnergy) =>
        BodyGrowth.Advance(world, entity, mass, availableEnergy);

    private static double Pick(RuntimeWorld world, Gene g) => world.Random(Id) < .5 ? g.First : g.Second;
    private static EvolutionBranch Branch(RuntimeWorld world, long id) =>
        world.State(Id).Read<JsonElement>("branch:" + id).Deserialize<EvolutionBranch>()!;

    private static long Found(RuntimeWorld world, Genome genome, long[] parents)
    {
        var state = world.State(Id);
        long id = state.Read<long>("nextBranch") + 1;
        state.Write("nextBranch", id);
        var branch = new EvolutionBranch(id, genome.Species, world.Age, parents, genome with { Branch = id },
            $"{genome.Species} {id}");
        state.Write("branch:" + id, JsonSerializer.SerializeToElement(branch));
        Record(world, "branch-founded", genome.Species, [id, .. parents]);
        return id;
    }

    private static long Record(RuntimeWorld world, string kind, string species, long[] branches,
        string? property = null, double? before = null, double? after = null, long? related = null,
        InheritedPart? beforePart = null, InheritedPart? afterPart = null)
    {
        long number = world.EvolutionHistory.Count == 0 ? 1 : world.EvolutionHistory[^1].Number + 1;
        world.EvolutionHistory.Add(new(number, world.Age, kind, species, branches, property, before, after, related, beforePart, afterPart));
        return number;
    }

    private static void LinkMutation(RuntimeWorld world, string species, long branch, long number)
    {
        var source = world.EvolutionHistory[checked((int)number - 1)];
        Record(world, "branch-mutation", species, [branch], source.Property, source.Before, source.After,
            number, source.BeforePart, source.AfterPart);
    }

    private void Census(RuntimeWorld world)
    {
        var state = world.State(Id);
        var populations = world.Service<IPopulationResolver>() ?? resolver;
        var counts = world.AllEntities.Where(e => e.Components.ContainsKey(EvolutionData.Component))
            .Select(e => (Entity: e, Data: e.Require(EvolutionData.Component)))
            .GroupBy(x => (Species: x.Data.Read<string>("species"), Branch: x.Data.Read<long>("branch"),
                Region: populations.Resolve(world, x.Entity)))
            .Select(g => new EvolutionPopulation(g.Key.Species, g.Key.Branch, g.Key.Region.X, g.Key.Region.Y, g.Count()))
            .OrderBy(g => g.Branch).ThenBy(g => g.Y).ThenBy(g => g.X).ToArray();
        state.Write("populations", JsonSerializer.SerializeToElement(counts));
        var totals = counts.GroupBy(c => c.Branch).ToDictionary(g => g.Key, g => g.Sum(c => c.Count));
        var pending = world.AllEntities.Where(e => e.Components.ContainsKey(EvolutionData.PendingComponent))
            .SelectMany(e => e.Require(EvolutionData.PendingComponent).Read<long[]>("branches", [])).ToHashSet();
        // Extinct branches are immutable history until a living or pending organism
        // refers to them again. Process the previous frontier and newly created IDs.
        // Old checkpoints have no frontier and perform a full census once.
        long through = state.Read<long>("censusThrough");
        long nextBranch = state.Read<long>("nextBranch");
        var candidates = state.Read<long[]>("censusFrontier", []).ToHashSet();
        candidates.UnionWith(totals.Keys);
        candidates.UnionWith(pending);
        for (long id = through + 1; id <= nextBranch; id++) candidates.Add(id);
        foreach (long id in candidates.Order())
        {
            int current = totals.GetValueOrDefault(id);
            int previous = state.Read<int>("count:" + id, -1);
            if (current == previous && (current > 0 || pending.Contains(id) || state.Values.ContainsKey("extinct:" + id)))
                continue;
            var branch = Branch(world, id);
            if (current == 0 && !pending.Contains(id) && !state.Values.ContainsKey("extinct:" + id) &&
                (previous >= 0 || branch.Parents.Length > 0))
            {
                Record(world, "branch-extinct", branch.Species, [id]);
                state.Write("extinct:" + id, world.Age);
            }
            if (current > 0) state.Values.Remove("extinct:" + id);
            if (current == previous) continue;
            Record(world, "population", branch.Species, [id], "living", Math.Max(0, previous), current);
            state.Write("count:" + id, current);
        }
        var frontier = candidates.Where(id => totals.ContainsKey(id) || pending.Contains(id) ||
            !state.Values.ContainsKey("extinct:" + id)).Order().ToArray();
        state.Write("censusFrontier", frontier);
        state.Write("censusThrough", nextBranch);
    }

    private sealed class FixedRegions(int columns, int rows) : IPopulationResolver
    {
        public (int X, int Y) Resolve(RuntimeWorld world, RuntimeEntity entity) =>
            (Math.Min(columns - 1, (int)Math.Floor(entity.Position.X * columns / world.Options.Width)),
             Math.Min(rows - 1, (int)Math.Floor(entity.Position.Y * rows / world.Options.Height)));
    }
}
