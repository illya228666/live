using ArtificialLife.Core;

namespace ArtificialLife.Modules.Garden;

internal readonly record struct FloraDispersal(double Trait)
{
    internal const string TraitKey = "dispersalTrait";
    internal const double SeedBudget = 0.24;
    private const string MutationStream = "flora.dispersal";

    internal double Distance(double sample) => (6 + sample * 8) * (1 + 0.3 * Trait);
    // Integrated growth returns the remainder of the dispersal budget to the parent cell.
    internal double SeedReserve => 0.20 - 0.03 * Trait;

    internal static FloraDispersal Read(ComponentData plant) => new(plant.Read<double>(TraitKey));

    internal static void Migrate(RuntimeWorld world)
    {
        var rng = world.State("rng:" + MutationStream);
        if (!rng.Values.ContainsKey("state"))
            rng.Write("state", world.State("rng:flora").Read<ulong>("state") ^ 0x5DA9420DF117F8A3UL);
        foreach (var plant in world.Entities.Where(entity => entity.Components.ContainsKey(RuntimeFlora.Plant)))
        {
            var data = plant.Require(RuntimeFlora.Plant);
            if (!data.Values.ContainsKey(TraitKey)) data.Write(TraitKey, 0.0);
        }
    }

    internal ComponentData CreateOffspring(RuntimeWorld world, double seedInterval, double distance, double? inheritedTrait = null, double seedMassScale = 1)
    {
        var seed = new ComponentData();
        seed.Write("biomass", SeedReserve * seedMassScale);
        seed.Write("seedInSeconds", seedInterval);
        seed.Write(TraitKey, inheritedTrait ?? Math.Clamp(Trait + (2 * world.Random(MutationStream) - 1) * 0.20, -1, 1));
        var state = world.State("flora");
        state.Write("dispersalBirths", state.Read<long>("dispersalBirths") + 1);
        state.Write("dispersalDistance", state.Read<double>("dispersalDistance") + distance);
        state.Write("dispersalReserve", state.Read<double>("dispersalReserve") + SeedReserve * seedMassScale);
        state.Write("dispersalParentTrait", state.Read<double>("dispersalParentTrait") + Trait);
        state.Write("dispersalParentTraitDistance", state.Read<double>("dispersalParentTraitDistance") + Trait * distance);
        return seed;
    }

    internal static IEnumerable<KeyValuePair<string, double>> Measure(RuntimeFrame frame)
    {
        var traits = frame.Entities.Where(entity => entity.Components.ContainsKey(RuntimeFlora.Plant))
            .Select(entity => entity.Components[RuntimeFlora.Plant].Read<double>(TraitKey)).ToArray();
        double mean = traits.DefaultIfEmpty().Average();
        var state = frame.ModuleState["flora"];
        return [
            KeyValuePair.Create("dispersalTraitMean", mean),
            KeyValuePair.Create("dispersalTraitVariance", traits.Select(trait => (trait - mean) * (trait - mean)).DefaultIfEmpty().Average()),
            KeyValuePair.Create("dispersalBirths", (double)state.Read<long>("dispersalBirths")),
            KeyValuePair.Create("dispersalDistance", state.Read<double>("dispersalDistance")),
            KeyValuePair.Create("dispersalReserve", state.Read<double>("dispersalReserve")),
            KeyValuePair.Create("dispersalParentTrait", state.Read<double>("dispersalParentTrait")),
            KeyValuePair.Create("dispersalParentTraitDistance", state.Read<double>("dispersalParentTraitDistance"))
        ];
    }
}
