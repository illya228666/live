using System.Globalization;
using System.Text.Json;
using ArtificialLife.Core;

namespace ArtificialLife.Modules.SeedlingCohorts;

/// <summary>Observes the first 200 steps after a new colony receives its Flora component.</summary>
public sealed class RuntimeSeedlingCohorts : IRuntimeModule
{
    private const string Id = "seedling-cohorts", Plant = "flora.plant", Enrolled = Id + ".enrolled";
    private const string PendingPrefix = "pending:";
    private const int WindowSteps = 200, MaxPending = 4096;
    private static readonly string[] MassGroups = ["below0_2", "atLeast0_2", "unknownMass"];

    public void Register(ModuleBuilder builder)
    {
        // Flora initializes before this registration. Capture initial biomass even if the
        // next physical system removes the colony during the same step.
        builder.Components.Add(new(Enrolled, 1, (world, entity) =>
            entity.Id >= world.ModuleState[Id].Values["nextEntityId"].GetInt64() &&
            entity.Components.ContainsKey(Plant), Enroll));
        builder.Systems.Add(new(Id + ".observe", Observe, ["flora.grow"]));
        builder.Metrics.Add(Measure);
    }

    public void Migrate(RuntimeWorld world, ModuleManifest? previous)
    {
        if (previous is null)
            world.State(Id).Write("nextEntityId", world.NextEntityId);
    }

    private static void Enroll(RuntimeWorld world, RuntimeEntity colony, ComponentData _)
    {
        var state = world.State(Id);
        int pending = state.Read<int>("pending");
        if (pending >= MaxPending)
        {
            Increment(state, "untrackedNewColonies");
            return;
        }

        var plant = colony.Require(Plant);
        int group = 2;
        if (plant.Values.TryGetValue("biomass", out var value) && value.ValueKind == JsonValueKind.Number &&
            value.TryGetDouble(out double mass) && double.IsFinite(mass) && mass > 0)
            group = mass < 0.2 ? 0 : 1;
        state.Write(PendingPrefix + colony.Id.ToString(CultureInfo.InvariantCulture), JsonSerializer.SerializeToElement(
            new Dictionary<string, long> { ["birthAge"] = world.Age, ["massGroup"] = group }));
        state.Write("pending", pending + 1);
    }

    private static void Observe(RuntimeWorld world)
    {
        var state = world.State(Id);
        if (state.Values["nextEntityId"].GetInt64() != world.NextEntityId)
        {
            // Advance the watermark before clearing markers so a later system cannot re-enroll them.
            state.Write("nextEntityId", world.NextEntityId);
            foreach (var entity in world.Entities)
                entity.Components.Remove(Enrolled);
        }

        int pending = state.Read<int>("pending");
        if (pending == 0) return;
        var due = state.Values.Where(pair => pair.Key.StartsWith(PendingPrefix, StringComparison.Ordinal) &&
            world.Age - pair.Value.GetProperty("birthAge").GetInt64() >= WindowSteps).ToArray();
        if (due.Length == 0) return;

        // Flora removes exhausted colonies and the allocator never reuses their IDs.
        var alive = world.Entities.Where(entity => entity.Components.ContainsKey(Plant)).Select(entity => entity.Id).ToHashSet();
        foreach (var (key, cohort) in due)
        {
            string group = MassGroups[cohort.GetProperty("massGroup").GetInt32()];
            Increment(state, "newColoniesCompleted");
            Increment(state, "completed_" + group);
            if (alive.Contains(long.Parse(key.AsSpan(PendingPrefix.Length), CultureInfo.InvariantCulture)))
            {
                Increment(state, "newColoniesSurvived");
                Increment(state, "survived_" + group);
            }
            state.Values.Remove(key);
        }
        state.Write("pending", pending - due.Length);

        // Checkpoint restore rebuilds this dictionary in iteration order. Compact its
        // deleted slots now so a new birth appends in both live and restored worlds.
        var remaining = state.Values.ToArray();
        state.Values.Clear();
        foreach (var (key, value) in remaining)
            state.Values.Add(key, value);
    }

    private static IEnumerable<KeyValuePair<string, double>> Measure(RuntimeFrame frame)
    {
        var state = frame.ModuleState[Id];
        foreach (string key in new[] { "newColoniesCompleted", "newColoniesSurvived", "pending", "untrackedNewColonies" })
            yield return KeyValuePair.Create(key, (double)state.Read<long>(key));
        foreach (string group in MassGroups)
        {
            yield return KeyValuePair.Create("completed_" + group, (double)state.Read<long>("completed_" + group));
            yield return KeyValuePair.Create("survived_" + group, (double)state.Read<long>("survived_" + group));
        }
    }

    private static void Increment(ComponentData state, string key) => state.Write(key, state.Read<long>(key) + 1);
}
