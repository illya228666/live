namespace ArtificialLife.Modules.Garden;

/// <summary>One tick: light sets an energy budget; water and minerals are finite stocks.</summary>
internal readonly record struct PlantResourceBudget(double Mass, double Potential, double Light,
    double Temperature, double Maintenance, double MaintenanceWater, double MaximumMass)
{
    internal const double WaterPerBiomass = .055, WaterCapacity = .012, MineralCapacity = .018;
    internal const string WaterKey = "waterReserve", MineralKey = "mineralReserve";

    internal static PlantResourceBudget Create(double mass, double dt, double maxGrowth, double maintenance,
        double lightShare, double celsius, double maximumMass = 1)
    {
        double heat = Math.Clamp((celsius - 24) / 30, 0, 1);
        double thermal = Math.Clamp(1 - Math.Max(0, celsius - 24) / 34 - Math.Max(0, 12 - celsius) / 16, 0, 1);
        double potential = maxGrowth * dt;
        // The configured rate is for a full-sized plant. The basal floor still makes
        // permanent starvation fatal, but a seedling need not support an adult canopy.
        double respiration = maintenance * (.20 + .80 * mass);
        return new(mass, potential, potential * lightShare, potential * thermal,
            respiration * dt * (1 + .48 * heat), (.00015 + .00017 * mass) * dt * (1 + heat), maximumMass);
    }

    internal double WaterDemand(double reserve, double dt)
    {
        double direct = MaintenanceWater + Math.Min(Light, Temperature) * WaterPerBiomass;
        return Math.Min(Math.Max(0, WaterCapacity - reserve) + direct, direct + Math.Max(0, WaterCapacity - reserve) * Math.Min(1, dt / 28));
    }

    internal double MineralDemand(double reserve, double maximum, double dt, double availableWater)
    {
        double waterBudget = Math.Max(0, availableWater - MaintenanceWater) / WaterPerBiomass;
        double direct = Math.Min(Math.Min(Light, Temperature), waterBudget);
        return Math.Min(maximum, direct + Math.Max(0, MineralCapacity - reserve) * Math.Min(1, dt / 20));
    }

    internal PlantResourceOutcome Settle(double water, double minerals)
    {
        double spentMaintenanceWater = Math.Min(water, MaintenanceWater);
        double deficit = 1 - spentMaintenanceWater / MaintenanceWater;
        double requestedMaintenance = Maintenance * (1 + deficit * .8);
        double waterForGrowth = (water - spentMaintenanceWater) / WaterPerBiomass;
        double capacity = Math.Max(0, MaximumMass - Mass + requestedMaintenance);
        double desired = Math.Min(Light, Temperature);
        double gross = Math.Max(0, Math.Min(Math.Min(desired, capacity), Math.Min(waterForGrowth, minerals)));
        double shed = Math.Min(Mass + gross, requestedMaintenance);
        double waterSpend = Math.Min(water, spentMaintenanceWater + gross * WaterPerBiomass);
        double remainingWater = Math.Min(WaterCapacity, water - waterSpend);
        double remainingMinerals = Math.Min(MineralCapacity, Math.Max(0, minerals - gross));
        string limit = gross >= capacity && capacity < Potential ? "capacity" :
            waterForGrowth <= gross && (waterForGrowth < desired || deficit > 0) ? "water" :
            minerals <= gross && minerals < desired ? "minerals" : Light <= Temperature ? "light" : "temperature";
        double waterStress = Math.Clamp(1 - water / (MaintenanceWater + desired * WaterPerBiomass), 0, 1);
        return new(Math.Clamp(Mass + gross - shed, 0, Math.Max(Mass, MaximumMass)), gross, shed, remainingWater,
            remainingMinerals, water - remainingWater, Math.Max(0, minerals - gross - remainingMinerals), waterStress, limit);
    }
}

internal readonly record struct PlantResourceOutcome(double Mass, double Growth, double Shed, double Water,
    double Minerals, double ToVapor, double ExcessMinerals, double WaterStress, string Limit);
