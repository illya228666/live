using ArtificialLife.Core;

namespace ArtificialLife.Modules.Reproduction;

/// <summary>Pair selection and gestation transitions. The caller supplies one species
/// in stable simulation order and owns its persisted state, resources and births.</summary>
public static class PairedReproduction
{
    /// <summary>Match from one eligibility snapshot. Apply births and conceptions in the
    /// caller's order. A due birth takes precedence; only a mutually chosen pair
    /// in contact can conceive. The result is the pre-transition set of pairs.</summary>
    public static IReadOnlyDictionary<long, RuntimeEntity> Advance(
        IReadOnlyCollection<RuntimeEntity> animals, double time, double mateRadius, double contactRadius,
        Func<RuntimeEntity, bool> ready, Func<RuntimeEntity, bool> gestatingRole,
        Func<RuntimeEntity, RuntimeEntity, bool> lessPreferred,
        Func<RuntimeEntity, double?> dueAt,
        Action<RuntimeEntity, RuntimeEntity> conceive, Action<RuntimeEntity> deliver)
    {
        var candidates = animals.Where(ready).ToArray();
        var choices = candidates.ToDictionary(animal => animal.Id, animal => candidates
            .Where(other => other.Id != animal.Id && gestatingRole(other) != gestatingRole(animal)
                && animal.Position.DistanceTo(other.Position) <= mateRadius)
            .MinBy(other => (lessPreferred(animal, other), animal.Position.DistanceTo(other.Position), other.Id)));
        var mutual = new Dictionary<long, RuntimeEntity>();
        foreach (var (id, mate) in choices)
            if (mate is not null && choices[mate.Id]?.Id == id)
                mutual.Add(id, mate);

        foreach (var animal in animals)
        {
            if (dueAt(animal) is double deadline && time >= deadline)
                deliver(animal);
            else if (gestatingRole(animal) && mutual.TryGetValue(animal.Id, out var mate)
                && animal.Position.DistanceTo(mate.Position) <= contactRadius)
                conceive(animal, mate);
        }

        return mutual;
    }
}
