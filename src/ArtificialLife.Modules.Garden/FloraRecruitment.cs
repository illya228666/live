using ArtificialLife.Core;

namespace ArtificialLife.Modules.Garden;

/// <summary>Read-only reach of the actual annulus used by the seed sampler.</summary>
internal sealed class FloraRecruitment
{
    private readonly Donor[] donors;
    private readonly bool hasCapacity;

    internal int MatureParents => donors.Length;
    internal int ReadyParents { get; }

    internal FloraRecruitment(EntitySnapshot[] plants, bool heritable, int cap, double seedMaturityMass)
    {
        hasCapacity = plants.Length < cap;
        donors = plants.Where(p => p.Components[RuntimeFlora.Plant].Read<double>("biomass") >= seedMaturityMass)
            .Select(p =>
            {
                var cell = p.Components[RuntimeFlora.Plant];
                var dispersal = new FloraDispersal(heritable ? cell.Read<double>(FloraDispersal.TraitKey) : 0);
                return new Donor(p.Position, dispersal.Distance(0), dispersal.Distance(1), cell.Read<double>("seedInSeconds") <= 0);
            }).ToArray();
        ReadyParents = hasCapacity ? donors.Count(d => d.TimerReady) : 0;
    }

    internal (bool MatureReach, bool ReadyReach) ReachAt(Position at)
    {
        bool mature = false;
        foreach (var donor in donors)
        {
            double distance = at.DistanceTo(donor.Position);
            if (distance < donor.Inner || distance >= donor.Outer) continue;
            mature = true;
            if (hasCapacity && donor.TimerReady) return (true, true);
        }
        return (mature, false);
    }

    internal int CapacityLimited => hasCapacity ? 0 : 1;
    private readonly record struct Donor(Position Position, double Inner, double Outer, bool TimerReady);
}
