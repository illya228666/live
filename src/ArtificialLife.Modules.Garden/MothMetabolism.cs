using ArtificialLife.Core;

namespace ArtificialLife.Modules.Garden;

internal sealed class MothMetabolism(RuntimeWorld world, ComponentData state, double maintenancePerSecond)
{
    internal const double BodyMass = 0.065, InitialReserve = 0.09, OffspringReserve = 0.035;
    private const double ReserveCapacity = 0.16, BirthThreshold = 0.145, UrgentReserve = 0.035;
    internal const double DefaultMaintenancePerSecond = 0.001;
    private const double FlightCostPerUnit = 0.0001, NormalMeal = 0.014;
    private readonly SoilExchange? soil = world.ModuleState.TryGetValue(RuntimeSoil.Id, out var soilState)
        ? new SoilExchange(soilState, world.Options) : null;

    internal static void SetMass(ComponentData moth, double reserve)
    {
        moth.Write("bodyMass", BodyMass);
        moth.Write("reserve", reserve);
    }

    internal bool Maintain(RuntimeEntity moth, ComponentData data, double elapsed)
    {
        if (data.Read<double>("reserve") < UrgentReserve)
            Eat(data, UrgentReserve - data.Read<double>("reserve"));
        double reserve = data.Read<double>("reserve");
        double bill = maintenancePerSecond * elapsed;
        double paid = Math.Min(reserve, bill);
        data.Write("reserve", reserve - paid);
        Account("metabolicWaste", paid);
        ReturnMatter(moth.Position, paid);
        if (reserve > bill)
        {
            if (world.Service<IEvolution>() is { } evolution)
            {
                double remainingReserve = reserve - paid;
                double mass = data.Read<double>("bodyMass");
                double targetMass = EvolutionData.Read(moth)?.TargetMass ?? BodyMass;
                double growth = Math.Min(Math.Max(0, remainingReserve - UrgentReserve), Math.Min(.002 * elapsed, Math.Max(0, targetMass - mass)));
                var development = evolution.Develop(world, moth, mass + growth, remainingReserve - growth);
                data.Write("bodyMass", development.BodyMass);
                data.Write("reserve", remainingReserve - growth - development.EnergySpent);
                double returned = development.MaterialLost + development.EnergySpent;
                Account("metabolicWaste", returned);
                ReturnMatter(moth.Position, returned);
            }
            return true;
        }

        double cargo = data.Read<double>("cargo");
        double remaining = data.Read<double>("bodyMass") + reserve - paid;
        Account("cargoReleased", cargo);
        Account("deadMothMass", remaining);
        ReturnMatter(moth.Position, remaining + cargo);
        state.Write("deaths", state.Read<long>("deaths") + 1);
        world.Entities.Remove(moth);
        return false;
    }

    internal void EatFromPickup(ComponentData moth, double? allocation = null)
    {
        // Keep some of the load for transport unless the reserve is critically low.
        Eat(moth, moth.Read<double>("reserve") < UrgentReserve ? double.MaxValue :
            allocation is double share ? moth.Read<double>("cargo") * Math.Clamp(share, 0, 1) : NormalMeal);
    }

    internal void UseRemainingCargo(ComponentData moth) => Eat(moth, double.MaxValue);

    internal double FundFlight(Position from, ComponentData moth, double requested)
    {
        double reserve = moth.Read<double>("reserve");
        double distance = Math.Min(requested, reserve / FlightCostPerUnit);
        double paid = Math.Min(reserve, distance * FlightCostPerUnit);
        moth.Write("reserve", reserve - paid);
        Account("metabolicWaste", paid);
        Account("flightExpenditure", paid);
        ReturnMatter(from, paid);
        return distance;
    }

    internal bool ReadyForOffspring(ComponentData moth) => moth.Read<double>("reserve") >= BirthThreshold;

    internal bool ProvisionOffspring(ComponentData moth, double additional = 0)
    {
        double reserve = moth.Read<double>("reserve");
        if (reserve < BirthThreshold) return false;
        moth.Write("reserve", reserve - (BodyMass + OffspringReserve + additional));
        state.Write("births", state.Read<long>("births") + 1);
        return true;
    }

    internal void Commit() => soil?.Commit();

    private void Eat(ComponentData moth, double limit)
    {
        double cargo = moth.Read<double>("cargo"), reserve = moth.Read<double>("reserve");
        double meal = Math.Min(cargo, Math.Min(limit, ReserveCapacity - reserve));
        if (meal <= 0) return;
        moth.Write("cargo", cargo - meal);
        moth.Write("reserve", reserve + meal);
        Account("cargoConsumed", meal);
    }

    private void ReturnMatter(Position position, double value)
    {
        if (soil is null) Account("externalizedMatter", value);
        else soil.Deposit(soil.CellAt(position), value);
    }

    private void Account(string field, double value) => state.Write(field, state.Read<double>(field) + value);
}
