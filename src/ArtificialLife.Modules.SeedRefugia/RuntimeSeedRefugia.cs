using ArtificialLife.Core;

namespace ArtificialLife.Modules.SeedRefugia;

/// <summary>Wet soil buffers local plant heat stress. Reuses rain cells; never adds an entity or a resource.</summary>
public sealed class RuntimeSeedRefugia : IRuntimeModule
{
    private const string Id = "seed-refugia", WetGround = "water-cycle.ground", Field = Id + ".cooling";
    private double maxRelief;

    public void Register(ModuleBuilder builder)
    {
        maxRelief = builder.Settings.Number("maxHeatRelief", 6);
        if (!double.IsFinite(maxRelief) || maxRelief is < 0 or > 12)
            throw new InvalidDataException("maxHeatRelief must be between 0 and 12.");
        builder.Components.Add(new(Field, 1, (_, e) => e.Components.ContainsKey(WetGround),
            (_, _, data) => data.Write("relief", 0.0)));
        builder.Systems.Add(new(Id + ".cool", Update, ["water-cycle.exchange"]));
        builder.Metrics.Add(frame =>
        {
            var values = frame.Entities.Where(e => e.Components.ContainsKey(Field))
                .Select(e => e.Components[Field].Read<double>("relief")).ToArray();
            return [KeyValuePair.Create("wetRefugia", (double)values.Count(v => v > 0.25)),
                KeyValuePair.Create("maxCooling", values.DefaultIfEmpty().Max())];
        });
    }

    public void Migrate(RuntimeWorld world, ModuleManifest? previous) => world.State(Id);

    private void Update(RuntimeWorld world)
    {
        foreach (var e in world.Entities.Where(e => e.Components.ContainsKey(Field) && e.Components.ContainsKey(WetGround)))
        {
            double wet = e.Require(WetGround).Read<double>("wetness");
            double x = double.IsFinite(wet) ? Math.Clamp((wet - 0.45) / 0.40, 0, 1) : 0;
            e.Require(Field).Write("relief", maxRelief * x * x * (3 - 2 * x));
        }
    }
}
