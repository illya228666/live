using ArtificialLife.Core;

namespace ArtificialLife.Modules.Garden;

internal static class MothNavigation
{
    internal const double Radius = 18;
    internal const double DepositBelow = 0.9;

    internal static RuntimeEntity? FindTarget(RuntimeWorld world, RuntimeEntity moth, ComponentData data,
        RuntimeEntity[] plants, double cargo, double pickupBiomass)
    {
        var eligible = plants.Where(plant => plant.Position.DistanceTo(moth.Position) <= Radius &&
            (cargo > 0 ? plant.Require("flora.plant").Read<double>("biomass") < DepositBelow
                       : plant.Require("flora.plant").Read<double>("biomass") >= pickupBiomass &&
                         plant.Require("pollination.bloom").Read<double>("nextPickupAt") <= world.Time)).ToArray();
        long targetId = data.Read<long>("target");
        long lastFlower = data.Read<long>("lastFlower");
        return eligible.FirstOrDefault(plant => plant.Id == targetId) ??
            eligible.Where(plant => eligible.Length == 1 || plant.Id != lastFlower).MinBy(plant =>
                (cargo > 0 ? plant.Require("flora.plant").Read<double>("biomass") : -plant.Require("flora.plant").Read<double>("biomass")) +
                plant.Position.DistanceTo(moth.Position) * 0.001 + world.Random("pollination") * 0.04);
    }

    internal static void Search(RuntimeWorld world, RuntimeEntity moth, ComponentData data, double distance)
    {
        // A bounded random turn perturbs the previous heading; between encounters there is no destination.
        double turn = 0.35 * Math.Min(1, Math.Sqrt(world.Options.TimeStep));
        double heading = data.Read<double>("heading") + (2 * world.Random("pollination") - 1) * turn;
        double dx = Math.Cos(heading);
        double dy = Math.Sin(heading);
        var (x, outgoingX) = Reflect(moth.Position.X + dx * distance, dx, world.Options.Width);
        var (y, outgoingY) = Reflect(moth.Position.Y + dy * distance, dy, world.Options.Height);
        moth.Position = new(x, y);
        data.Write("heading", Math.Atan2(outgoingY, outgoingX));
    }

    internal static void RecordFlight(ComponentData state, double distance, bool searching)
    {
        state.Write("flightDistance", state.Read<double>("flightDistance") + distance);
        if (searching) state.Write("searchDistance", state.Read<double>("searchDistance") + distance);
    }

    internal static IEnumerable<KeyValuePair<string, double>> Measure(RuntimeFrame frame)
    {
        var state = frame.ModuleState["pollination"];
        double flight = state.Read<double>("flightDistance");
        double search = state.Read<double>("searchDistance");
        return [
            KeyValuePair.Create("searchingMoths", (double)state.Read<int>("searchingMoths")),
            KeyValuePair.Create("flightDistance", flight),
            KeyValuePair.Create("searchDistance", search),
            KeyValuePair.Create("searchFlightFraction", flight > 0 ? search / flight : 0),
            KeyValuePair.Create("flightExpenditure", state.Read<double>("flightExpenditure"))
        ];
    }

    private static (double Coordinate, double Direction) Reflect(double coordinate, double direction, double extent)
    {
        if (coordinate > 0 && coordinate < extent) return (coordinate, direction);
        // Fold an arbitrary number of wall crossings into the permitted interval.
        double period = extent * 2;
        double offset = coordinate % period;
        if (offset < 0) offset += period;
        if (offset == 0) return (0, Math.Abs(direction));
        if (offset == extent) return (extent, -Math.Abs(direction));
        return offset < extent ? (offset, direction) : (period - offset, -direction);
    }
}
