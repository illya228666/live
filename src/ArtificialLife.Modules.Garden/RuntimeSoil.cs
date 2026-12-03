using ArtificialLife.Core;

namespace ArtificialLife.Modules.Garden;

/// <summary>Local organic and mineral mass in world-owned cell arrays.</summary>
public sealed class RuntimeSoil : IRuntimeModule
{
    internal const string Id = "soil";
    internal const string Root = "soil.root";
    internal const int Width = 16;
    private double mineralizationPerSecond, uptakePerSecond, mineralExchangePerSecond;

    public void Register(ModuleBuilder builder)
    {
        mineralizationPerSecond = builder.Settings.Number("mineralizationPerSecond", 0.015);
        uptakePerSecond = builder.Settings.Number("uptakePerSecond", 0.003);
        mineralExchangePerSecond = builder.Settings.Number("mineralExchangePerSecond", 0);
        if (!double.IsFinite(mineralizationPerSecond) || mineralizationPerSecond < 0 ||
            !double.IsFinite(uptakePerSecond) || uptakePerSecond < 0 ||
            !double.IsFinite(mineralExchangePerSecond) || mineralExchangePerSecond < 0)
            throw new InvalidDataException("Invalid soil settings.");
        builder.Components.Add(new(Root, 1, (_, entity) => entity.Components.ContainsKey(RuntimeFlora.Plant),
            (_, _, data) => data.Write("uptakePerSecond", 0.0)));
        builder.Systems.Add(new("soil.mineralize", Mineralize, ["flora.grow"]));
        builder.Metrics.Add(frame =>
        {
            var state = frame.ModuleState[Id];
            var roots = frame.Entities.Where(e => e.Components.ContainsKey(Root))
                .Select(e => e.Components[Root].Read<double>("uptakePerSecond")).ToArray();
            var mineral = state.Read<double[]>("mineral");
            double oneSecondOfUptake = state.Read<double>("uptakePerSecond");
            return [
                KeyValuePair.Create("organicAdded", state.Read<double>("organicAdded")),
                KeyValuePair.Create("organicStock", state.Read<double[]>("organic").Sum()),
                KeyValuePair.Create("mineralStock", mineral.Sum()),
                // A supplied cell can fund one root's configured uptake for one second.
                KeyValuePair.Create("mineralSuppliedCells", (double)mineral.Count(mass => mass > 0 && mass >= oneSecondOfUptake)),
                KeyValuePair.Create("mineralized", state.Read<double>("mineralized")),
                KeyValuePair.Create("rootUptake", state.Read<double>("rootUptake")),
                KeyValuePair.Create("mineralExported", state.Read<double>("mineralExported")),
                KeyValuePair.Create("mineralTransferred", state.Read<double>("mineralTransferred")),
                KeyValuePair.Create("activeRoots", (double)roots.Count(rate => rate > 0)),
                KeyValuePair.Create("rootUptakePerSecond", roots.Sum())
            ];
        });
    }

    public void Migrate(RuntimeWorld world, ModuleManifest? previous)
    {
        var state = world.State(Id);
        if (previous is null)
        {
            state.Write("organic", new double[Width * Width]);
            state.Write("mineral", new double[Width * Width]);
        }
        state.Write("uptakePerSecond", uptakePerSecond);
    }

    private void Mineralize(RuntimeWorld world)
    {
        var state = world.State(Id);
        var organic = state.Read<double[]>("organic");
        var mineral = state.Read<double[]>("mineral");
        double fraction = 1 - Math.Exp(-mineralizationPerSecond * world.Options.TimeStep);
        double total = 0;
        for (int i = 0; i < organic.Length; i++)
        {
            double converted = organic[i] * fraction;
            organic[i] -= converted;
            mineral[i] += converted;
            total += converted;
        }
        if (mineralExchangePerSecond > 0)
            mineral = ExchangeMineral(state, mineral, world.Options.TimeStep);
        state.Write("organic", organic);
        state.Write("mineral", mineral);
        state.Write("mineralized", state.Read<double>("mineralized") + total);
    }

    private double[] ExchangeMineral(ComponentData state, double[] stock, double elapsed)
    {
        // Split at most half the stock across four edges, even after a very long step.
        double weight = (1 - Math.Exp(-2 * mineralExchangePerSecond * elapsed)) / 8;
        var next = new double[stock.Length];
        double exported = 0, transferred = 0;
        for (int y = 0; y < Width; y++)
        for (int x = 0; x < Width; x++)
        {
            int cell = y * Width + x;
            double share = stock[cell] * weight;
            next[cell] += stock[cell] * (1 - 4 * weight);
            if (x > 0) next[cell - 1] += share;
            else exported += share;
            if (y > 0) next[cell - Width] += share;
            else exported += share;
            if (x < Width - 1)
            {
                next[cell + 1] += share;
                transferred += Math.Abs(stock[cell] - stock[cell + 1]) * weight;
            }
            else exported += share;
            if (y < Width - 1)
            {
                next[cell + Width] += share;
                transferred += Math.Abs(stock[cell] - stock[cell + Width]) * weight;
            }
            else exported += share;
        }
        state.Write("mineralExported", state.Read<double>("mineralExported") + exported);
        // Count the absolute net exchange across each internal edge once.
        state.Write("mineralTransferred", state.Read<double>("mineralTransferred") + transferred);
        return next;
    }
}

internal sealed class SoilExchange(ComponentData state, WorldOptions options)
{
    private readonly double[] organic = state.Read<double[]>("organic");
    private readonly double[] mineral = state.Read<double[]>("mineral");
    private readonly double[] demand = new double[RuntimeSoil.Width * RuntimeSoil.Width];
    private readonly double[] delivered = new double[RuntimeSoil.Width * RuntimeSoil.Width];
    private double added;
    internal double UptakeLimit { get; } = state.Read<double>("uptakePerSecond") * options.TimeStep;

    internal int CellAt(Position position)
    {
        int x = Math.Clamp((int)(position.X / options.Width * RuntimeSoil.Width), 0, RuntimeSoil.Width - 1);
        int y = Math.Clamp((int)(position.Y / options.Height * RuntimeSoil.Width), 0, RuntimeSoil.Width - 1);
        return y * RuntimeSoil.Width + x;
    }

    internal void Claim(int cell, double mass) => demand[cell] += mass;

    internal double Uptake(int cell, double claimed)
    {
        if (claimed == 0) return 0;
        double allocated = claimed * Math.Min(1, mineral[cell] / demand[cell]);
        double taken = Math.Min(allocated, Math.Max(0, mineral[cell] - delivered[cell]));
        delivered[cell] += taken;
        return taken;
    }

    internal void Deposit(int cell, double mass)
    {
        organic[cell] += mass;
        added += mass;
    }

    internal void Commit()
    {
        for (int i = 0; i < mineral.Length; i++) mineral[i] -= delivered[i];
        state.Write("organic", organic);
        state.Write("mineral", mineral);
        state.Write("organicAdded", state.Read<double>("organicAdded") + added);
        state.Write("rootUptake", state.Read<double>("rootUptake") + delivered.Sum());
    }
}
