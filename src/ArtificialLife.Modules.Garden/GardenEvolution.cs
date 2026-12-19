using ArtificialLife.Core;

namespace ArtificialLife.Modules.Garden;

internal static class GardenEvolution
{
    internal static double AdditionalDemand(Genome child, Genome parent, double baseMass)
    {
        double parentSize = parent.Parts?.Sum(p => p.Size) ?? 1;
        double childSize = child.Parts?.Sum(p => p.Size) ?? 1;
        return baseMass * Math.Max(0, childSize / Math.Max(.01, parentSize) - 1);
    }

    internal static double AdditionalContribution(Genome parent, double available, double demand) =>
        Math.Min(demand, Math.Max(0, available) * Math.Clamp(parent.Value("parent.investment"), 0, 1));
    internal static Genome? Plant(RuntimeWorld world, RuntimeEntity plant)
    {
        if (world.Service<IEvolution>() is null) return null;
        var existing = EvolutionData.Read(plant);
        if (existing is not null) return existing;
        double trait = plant.Require("flora.plant").Read<double>("dispersalTrait");
        return EvolutionData.Ensure(world, plant, NewGenome("Растение", 1,
            [new("base", "stem", null, .3, .3), new("root", "root", "base", .3, .3),
                new("leaf", "leaf", "base", .4, .4)], new Gene("dispersal", -1, 1, trait, trait, .20)));
    }

    internal static Genome? Boar(RuntimeWorld world, RuntimeEntity boar)
    {
        if (world.Service<IEvolution>() is null) return null;
        var existing = EvolutionData.Read(boar);
        if (existing is not null) return existing;
        double[] genes = boar.Require(BoarLifecycle.Component).Read<double[]>("genes");
        return EvolutionData.Ensure(world, boar, NewGenome("Кабан", BoarLifecycle.AdultMass * BoarLifecycle.Scale(boar.Require(BoarLifecycle.Component)),
            [new("base", "animal-body", null, .7, .7), new("legs", "leg", "base", .3, .3)],
            new Gene("fertility", 0, 1, genes[0], genes[1], .15),
            new Gene("search", 0, 1, genes[2], genes[3], .15)));
    }

    internal static Genome? Moth(RuntimeWorld world, RuntimeEntity moth) =>
        EvolutionData.Read(moth) ?? EvolutionData.Ensure(world, moth, NewGenome("Мотылёк", .065,
            [new("base", "insect-body", null, .5, .5), new("wings", "wing", "base", .5, .5)],
            new Gene("wing.area", 0, 2, 1, 1, .2), new Gene("food.allocation", 0, 1, .65, .65, .15)));

    private static Genome NewGenome(string species, double nominalMass, InheritedPart[] parts, params Gene[] traits) => new(species,
        [.. traits, new("mutation.stability", 0, 2, 1, 1, .1),
            new("parent.investment", 0, 1, 0, 0, .1),
            new("growth.redistribution", 0, 1, 0, 0, .1),
            new("growth.recycling", 0, 1, 0, 0, .1)], Parts: parts, NominalMass: nominalMass);
}
