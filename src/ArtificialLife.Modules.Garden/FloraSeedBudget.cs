using ArtificialLife.Core;

namespace ArtificialLife.Modules.Garden;

/// <summary>Converts a share of realized tissue growth into one finite seed reserve.</summary>
internal static class FloraSeedBudget
{
    internal const string Reserve = "seedReserveMass";

    internal static double Allocate(ComponentData plant, ComponentData state, double initial, double potential, double fraction, double protectedMass)
    {
        double stored = plant.Read<double>(Reserve);
        double transfer = Math.Min((potential - initial) * fraction,
            Math.Min(potential - protectedMass, FloraDispersal.SeedBudget - stored));
        if (transfer <= 0) return Math.Min(1, potential);
        // Exact full-budget value keeps readiness independent of floating-point addition near the ceiling.
        plant.Write(Reserve, transfer == FloraDispersal.SeedBudget - stored ? FloraDispersal.SeedBudget : stored + transfer);
        Add(state, "seedReserveAllocated", transfer);
        return Math.Min(1, potential - transfer);
    }

    internal static bool IsReady(ComponentData plant) => plant.Read<double>(Reserve) >= FloraDispersal.SeedBudget;

    internal static void Spend(ComponentData plant, ComponentData state)
    {
        plant.Write(Reserve, 0.0);
        Add(state, "seedReserveSpent", FloraDispersal.SeedBudget);
    }

    internal static void Release(ComponentData plant, ComponentData state, SoilExchange? soil, int cell, bool reabsorb)
    {
        double stored = plant.Read<double>(Reserve);
        if (!plant.Values.Remove(Reserve) || stored <= 0) return;
        double reabsorbed = reabsorb ? Math.Min(stored, 1 - plant.Read<double>("biomass")) : 0;
        if (reabsorbed > 0) plant.Write("biomass", plant.Read<double>("biomass") + reabsorbed);
        double excess = stored - reabsorbed;
        if (soil is null) Add(state, "seedReserveExternalized", excess);
        else soil.Deposit(cell, excess);
        Add(state, "seedReserveReleased", stored);
    }

    internal static IEnumerable<KeyValuePair<string, double>> Measure(RuntimeFrame frame)
    {
        var reserves = frame.Entities.Where(e => e.Components.ContainsKey(RuntimeFlora.Plant))
            .Select(e => e.Components[RuntimeFlora.Plant].Read<double>(Reserve)).ToArray();
        var state = frame.ModuleState["flora"];
        return [
            KeyValuePair.Create("seedReserveMass", reserves.Sum()),
            KeyValuePair.Create("seedReady", (double)reserves.Count(r => r >= FloraDispersal.SeedBudget)),
            KeyValuePair.Create("seedReserveAllocated", state.Read<double>("seedReserveAllocated")),
            KeyValuePair.Create("seedReserveSpent", state.Read<double>("seedReserveSpent")),
            KeyValuePair.Create("seedReserveReleased", state.Read<double>("seedReserveReleased")),
            KeyValuePair.Create("seedReserveExternalized", state.Read<double>("seedReserveExternalized")),
            KeyValuePair.Create("seedAttemptsOutOfBounds", (double)state.Read<long>("seedAttemptsOutOfBounds")),
            KeyValuePair.Create("seedAttemptsCrowded", (double)state.Read<long>("seedAttemptsCrowded"))
        ];
    }

    private static void Add(ComponentData state, string key, double value)
    {
        if (value > 0) state.Write(key, state.Read<double>(key) + value);
    }
}
