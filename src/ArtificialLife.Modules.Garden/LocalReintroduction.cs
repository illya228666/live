using ArtificialLife.Core;

namespace ArtificialLife.Modules.Garden;

/// <summary>One explicit migration of a depleted World Only habitat. No retry on extinction.</summary>
internal static class LocalReintroduction
{
    internal const string Setting = "reintroduceFromForage";
    private const string Pending = "forageReleasePending";

    internal static void Schedule(RuntimeWorld world, ModuleManifest? previous, ComponentData state, bool enabled, string component)
    {
        if (!enabled || world.HasAgent || previous is null || state.Read<bool>("forageReleaseChecked")) return;
        state.Write("forageReleaseChecked", true);
        if (!new RuntimeSettings(previous.Settings).Boolean(Setting) && !world.Entities.Any(e => e.Components.ContainsKey(component)))
            state.Write(Pending, true);
    }

    internal static void Release(RuntimeWorld world, ComponentData state, string component, int groups,
        double groupMass, double radius, Action<Position> introduce)
    {
        if (!state.Values.Remove(Pending) || world.Entities.Any(e => e.Components.ContainsKey(component))) return;
        // The founder stock is paid before any entity is created. Keep at least half the
        // standing tissue at each donor and only use plants within normal foraging range.
        var plants = world.Entities.Where(e => e.Components.ContainsKey(RuntimeFlora.Plant)).ToArray();
        double Mass(RuntimeEntity e) => e.Require(RuntimeFlora.Plant).Read<double>("biomass");
        foreach (var site in plants.OrderByDescending(Mass).ThenBy(e => e.Id).Take(groups))
        {
            var donors = plants.Where(e => site.Position.DistanceTo(e.Position) <= radius).ToArray();
            double available = donors.Sum(Mass);
            if (available < 2 * groupMass) continue;
            foreach (var donor in donors)
                donor.Require(RuntimeFlora.Plant).Write("biomass", Mass(donor) * (1 - groupMass / available));
            introduce(site.Position);
            state.Write("reintroductionMass", state.Read<double>("reintroductionMass") + groupMass);
        }
    }
}
