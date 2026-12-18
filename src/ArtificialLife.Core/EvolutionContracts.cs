using System.Text.Json;

namespace ArtificialLife.Core;

public sealed record Gene(string Key, double Minimum, double Maximum, double First, double Second,
    double MutationStep, double MutationFactor = 1, bool DominantFirst = false)
{
    public double Expressed => DominantFirst ? First : (First + Second) / 2;
}

public sealed record PhysicalPart(string Key, string Label, string Shape, string Color,
    double Support = 0, double Lift = 0, double Absorption = 0, double Surface = 0,
    double Hook = 0, double Fibres = 0, bool Natural = true, Dictionary<string, double>? Properties = null);
public sealed record InheritedPart(string Key, string Kind, string? Attachment, double First, double Second,
    double Conductance = 1, bool Recessive = false)
{
    public double Size => Recessive && (First == 0 || Second == 0) ? 0 : (First + Second) / 2;
}
public sealed record BodyNode(string Key, double Mass, double Stock);
public sealed record DevelopedPart(string Key, string Kind, string Shape, string Color, double Size, double Mass, string? Attachment);
public sealed record BodyDevelopment(double BodyMass, double EnergySpent, double MaterialLost);
public sealed record PartCatalogue(PhysicalPart[] Parts);
public sealed record EvolutionIntervention(string Id, string Mode, string Part, string? Species = null,
    long? Branch = null, long[]? Recipients = null, double Size = .2, double Material = .02, double X = 0, double Y = 0);
public sealed record InterventionCatalogue(EvolutionIntervention[] Commands);
public sealed record OrganismFactory(string Species, Func<RuntimeWorld, Position, RuntimeEntity> Create,
    Action<RuntimeWorld, RuntimeEntity, double> AddMaterial, Func<RuntimeEntity, double>? Mass = null);
public sealed record OrganismCatalogue(OrganismFactory[] Factories);
public sealed record MutationInfluence(string Key, Func<RuntimeWorld, Position, double> Evaluate);
public sealed record MutationEnvironment(MutationInfluence[] Influences);

public sealed record Genome(string Species, Gene[] Genes, long Branch = 0, InheritedPart[]? Parts = null, double NominalMass = 1)
{
    public Gene Gene(string key) => Genes.Single(g => g.Key == key);
    public double Value(string key, double fallback = 0) => Genes.FirstOrDefault(g => g.Key == key)?.Expressed ?? fallback;
    public double TargetMass => NominalMass * Math.Max(.05, Parts?.Sum(p => p.Size) ?? 1);
}

public sealed record EvolutionOffspring(Genome Genome, long[] Parents, bool FormsBranch, long[] Mutations);
public sealed record EvolutionBranch(long Id, string Species, long Age, long[] Parents, Genome Reference, string Name);
public sealed record EvolutionEvent(long Number, long Age, string Kind, string Species, long[] Branches,
    string? Property = null, double? Before = null, double? After = null, long? Related = null,
    InheritedPart? BeforePart = null, InheritedPart? AfterPart = null);
public sealed record EvolutionPopulation(string Species, long Branch, int X, int Y, int Count);
public interface IPopulationResolver
{
    (int X, int Y) Resolve(RuntimeWorld world, RuntimeEntity entity);
}

/// <summary>Shared value contract. Organism packages own reproduction timing and physical costs.</summary>
public interface IEvolution
{
    Genome Founder(RuntimeWorld world, RuntimeEntity entity, Genome initial);
    EvolutionOffspring Inherit(RuntimeWorld world, Genome first, Genome? second, Position position);
    Genome Birth(RuntimeWorld world, RuntimeEntity child, EvolutionOffspring offspring);
    BodyDevelopment Develop(RuntimeWorld world, RuntimeEntity entity, double mass, double availableEnergy);
}

public static class EvolutionData
{
    public const string Component = "evolution.genome";
    public const string PendingComponent = "evolution.pending";
    public static Genome? Read(RuntimeEntity entity) =>
        entity.Components.TryGetValue(Component, out var data) ? data.Read<JsonElement>("genome").Deserialize<Genome>() : null;

    public static void Write(RuntimeEntity entity, Genome genome)
    {
        var data = new ComponentData();
        data.Write("genome", JsonSerializer.SerializeToElement(genome));
        data.Write("species", genome.Species);
        data.Write("branch", genome.Branch);
        entity.Components[Component] = data;
    }

    public static Genome? Ensure(RuntimeWorld world, RuntimeEntity entity, Genome initial) =>
        Read(entity) ?? world.Service<IEvolution>()?.Founder(world, entity, initial);

    public static double PhysicalEffect(RuntimeEntity entity, RuntimeWorld world, Func<PhysicalPart, double> property, double fallback = 1)
    {
        var catalog = world.Service<PartCatalogue>();
        if (catalog is null || !entity.Components.TryGetValue(Component, out var data) ||
            !data.Values.TryGetValue("parts", out var value)) return fallback;
        var parts = value.Deserialize<DevelopedPart[]>()!;
        return parts.Sum(part => property(catalog.Parts.Single(d => d.Key == part.Kind)) * part.Size);
    }
}
