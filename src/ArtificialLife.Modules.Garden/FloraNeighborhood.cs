using ArtificialLife.Core;

namespace ArtificialLife.Modules.Garden;

/// <summary>Local queries over one immutable growth sample or incrementally occupied seed sites.</summary>
internal sealed class FloraNeighborhood(double cellSize)
{
    private readonly Dictionary<(long X, long Y), List<(long Id, Position At, double Mass)>> cells = [];

    internal void Add(long id, Position at, double mass)
    {
        var cell = Cell(at);
        if (!cells.TryGetValue(cell, out var plants)) cells.Add(cell, plants = []);
        plants.Add((id, at, mass));
    }

    internal (int Neighbors, double Shade) Competition(Position at, long self, double radius)
    {
        int neighbors = 0;
        double shade = 0, squared = radius * radius;
        foreach (var plant in Near(at))
        {
            if (plant.Id == self) continue;
            double dx = at.X - plant.At.X, dy = at.Y - plant.At.Y;
            double distance = dx * dx + dy * dy;
            if (distance >= squared) continue;
            neighbors++;
            // A large crown shades more; influence tapers to zero at the boundary.
            shade += Math.Clamp(plant.Mass, 0, 1) * (1 - distance / squared);
        }
        return (neighbors, shade);
    }

    internal bool Occupied(Position at, double radius)
    {
        double squared = radius * radius;
        foreach (var plant in Near(at))
        {
            double dx = at.X - plant.At.X, dy = at.Y - plant.At.Y;
            if (dx * dx + dy * dy < squared) return true;
        }
        return false;
    }

    private IEnumerable<(long Id, Position At, double Mass)> Near(Position at)
    {
        var (cx, cy) = Cell(at);
        // Callers choose a cell size at least as large as their largest radius.
        for (int dy = -1; dy <= 1; dy++)
        for (int dx = -1; dx <= 1; dx++)
            if (cells.TryGetValue((cx + dx, cy + dy), out var plants))
                foreach (var plant in plants) yield return plant;
    }

    private (long X, long Y) Cell(Position at) => (Index(at.X), Index(at.Y));

    private long Index(double coordinate) => (long)Math.Clamp(Math.Floor(coordinate / Math.Max(cellSize, 1e-6)), -9e18, 9e18);
}
