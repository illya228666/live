using ArtificialLife.Core;
using ArtificialLife.Modules.Reproduction;
using Xunit;

namespace ArtificialLife.Tests;

public sealed class PairedReproductionTests
{
    [Fact]
    public void SyntheticSpeciesUsesItsOwnContactRangeAndGestationState()
    {
        var carrier = Animal(3, 5);
        var partner = Animal(9, 7);
        double? due = null;
        var events = new List<string>();

        IReadOnlyDictionary<long, RuntimeEntity> Advance(double time) =>
            PairedReproduction.Advance([carrier, partner], time, 4, .5,
                e => e != carrier || due is null, e => e == carrier, (_, _) => false,
                e => e == carrier ? due : null,
                (a, b) => { Assert.Same(carrier, a); Assert.Same(partner, b); due = time + 7; events.Add("conceived"); },
                e => { Assert.Same(carrier, e); due = null; events.Add("delivered"); });

        var pairs = Advance(1);
        Assert.Same(partner, pairs[carrier.Id]);
        Assert.Same(carrier, pairs[partner.Id]);
        Assert.Empty(events);
        partner.Position = new(5.5, 0);
        Advance(2);
        Assert.Equal(9, due);
        Advance(8.99);
        Assert.Equal(new[] { "conceived" }, events);
        Assert.Empty(Advance(9));
        Assert.Equal(new[] { "conceived", "delivered" }, events);
    }

    [Fact]
    public void MutualChoiceUsesPreferenceThenDistanceAndStableId()
    {
        var first = Animal(9, 0);
        var kin = Animal(2, 1);
        var preferred = Animal(4, 2);
        var tied = Animal(5, 2);
        var conceived = new List<long>();
        var mates = PairedReproduction.Advance([first, tied, kin, preferred], 0, 3, 3,
            _ => true, e => e == first, (_, b) => b == kin,
            _ => null, (_, partner) => conceived.Add(partner.Id), _ => throw new InvalidOperationException());
        Assert.Equal(new long[] { 4 }, conceived);
        Assert.Equal(2, mates.Count);
        Assert.Same(preferred, mates[first.Id]);
    }

    private static RuntimeEntity Animal(long id, double x) => new() { Id = id, Position = new(x, 0) };
}
