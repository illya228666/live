using System.Text.Json;
using ArtificialLife.Core;

namespace ArtificialLife.Hosting;

public static class WorldValidation
{
    public static void EnsureEquivalent(RuntimeFrame expected, RuntimeFrame actual, string phase)
    {
        // Checkpointing compacts dictionary slots. Later additions can appear in a different
        // property order even when the simulation state is identical. Arrays stay ordered.
        var left = JsonSerializer.SerializeToElement(expected);
        var right = JsonSerializer.SerializeToElement(actual);
        if (!JsonElement.DeepEquals(left, right))
            throw new InvalidDataException($"Validation {phase} mismatch at {Difference(left, right, "$")}.");
    }

    private static string Difference(JsonElement left, JsonElement right, string path)
    {
        if (left.ValueKind != right.ValueKind) return path;
        if (left.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in left.EnumerateObject())
            {
                string child = $"{path}.{property.Name}";
                if (!right.TryGetProperty(property.Name, out var value)) return child;
                if (!JsonElement.DeepEquals(property.Value, value)) return Difference(property.Value, value, child);
            }
            foreach (var property in right.EnumerateObject())
                if (!left.TryGetProperty(property.Name, out _)) return $"{path}.{property.Name}";
        }
        if (left.ValueKind == JsonValueKind.Array)
        {
            if (left.GetArrayLength() != right.GetArrayLength()) return path + ".length";
            for (int i = 0; i < left.GetArrayLength(); i++)
                if (!JsonElement.DeepEquals(left[i], right[i])) return Difference(left[i], right[i], $"{path}[{i}]");
        }
        return path;
    }
}
