using System.Text.Json;
using ArtificialLife.Core;
using ArtificialLife.Hosting;
using Xunit;

namespace ArtificialLife.Tests;

public sealed class WorldValidationTests
{
    [Fact]
    public void EquivalentContinuationIgnoresDictionarySlotReuseAfterCheckpoint()
    {
        var data = new ComponentData();
        data.Write("expired", true);
        data.Write("stored", 4);
        data.Values.Remove("expired");
        var restored = JsonSerializer.Deserialize<ComponentData>(JsonSerializer.Serialize(data))!;
        data.Write("newState", 1);
        restored.Write("newState", 1);

        var left = Frame(data);
        var right = Frame(restored);
        Assert.False(left.Equals(right));
        WorldValidation.EnsureEquivalent(left, right, "continuation");
    }

    [Fact]
    public void ContinuationStillRejectsChangedValuesAndOrderedSequences()
    {
        var data = new ComponentData();
        var restored = new ComponentData();
        data.Write("stocks", new[] { 1, 2 });
        restored.Write("stocks", new[] { 2, 1 });

        var ex = Assert.Throws<InvalidDataException>(() => WorldValidation.EnsureEquivalent(Frame(data), Frame(restored), "continuation"));
        Assert.Contains("$.ModuleState.soil.Values.stocks[0]", ex.Message);
    }

    private static RuntimeFrame Frame(ComponentData data) => new(5, 5, 1000, 100, 1, null!, [],
        new Dictionary<string, ComponentSnapshot> { ["soil"] = ComponentSnapshot.Capture(data) });
}
