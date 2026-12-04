using ArtificialLife.Core;

namespace ArtificialLife.Modules.Garden;

/// <summary>One flora tick's transaction against the existing water-cycle reservoirs.</summary>
internal sealed class RootWaterExchange
{
    private const string Module = "water-cycle", Ground = Module + ".ground";
    private const int MaxSide = 64;
    private readonly RuntimeWorld world;
    private readonly ComponentData? state;
    private readonly Cell?[,]? grid;
    private readonly int side;
    private readonly double dx, dy;
    private readonly Dictionary<long, ClaimData> claims = [];
    private bool allocated, committed;
    private double vaporReturned;

    internal RootWaterExchange(RuntimeWorld world)
    {
        this.world = world;
        if (!world.ModuleState.TryGetValue(Module, out var current) ||
            !current.Values.ContainsKey("vapor") || !current.Values.ContainsKey("totalWater")) return;

        var cells = world.Entities.Where(entity => entity.Components.ContainsKey(Ground)).ToArray();
        // WaterCycle lays out a square number of cells, centered in equal-width rectangles.
        // Refuse to infer a different topology from an incomplete or misaligned grid.
        int n = (int)Math.Sqrt(cells.Length);
        if (n is < 1 or > MaxSide || n * n != cells.Length) return;
        double width = world.Options.Width / n, height = world.Options.Height / n;
        if (!double.IsFinite(width) || width <= 0 || !double.IsFinite(height) || height <= 0) return;
        var index = new Cell?[n, n];
        foreach (var entity in cells)
        {
            if (!world.Contains(entity.Position)) return;
            double column = entity.Position.X / width, row = entity.Position.Y / height;
            int x = Math.Min((int)column, n - 1), y = Math.Min((int)row, n - 1);
            if (Math.Abs(column - (x + .5)) > 1e-6 || Math.Abs(row - (y + .5)) > 1e-6 || index[x, y] is not null)
                return;
            var data = entity.Require(Ground);
            double stock = data.Read("wetness", double.NaN);
            if (!double.IsFinite(stock) || stock is < 0 or > 1) return;
            index[x, y] = new(data, stock);
        }
        state = current;
        grid = index;
        side = n;
        dx = width;
        dy = height;
    }

    internal bool Available => grid is not null;

    internal void Claim(RuntimeEntity plant, double radius, double requested)
    {
        if (grid is null || !world.Contains(plant.Position) || !double.IsFinite(radius) || radius < 0 ||
            !double.IsFinite(requested) || requested <= 0) return;
        if (allocated || committed || claims.ContainsKey(plant.Id))
            throw new InvalidOperationException("Stage each plant's water claim once, before calculating uptake.");

        var pos = plant.Position;
        int x0 = Index(pos.X - radius, dx), x1 = Index(pos.X + radius, dx);
        int y0 = Index(pos.Y - radius, dy), y1 = Index(pos.Y + radius, dy);
        var local = new List<(Cell Cell, double Weight)>();
        double weightSum = 0;
        for (int y = y0; y <= y1; y++)
        for (int x = x0; x <= x1; x++)
        {
            var cell = grid[x, y]!;
            if (cell.Stock == 0) continue;
            double nearestX = Math.Clamp(pos.X, x * dx, (x + 1) * dx);
            double nearestY = Math.Clamp(pos.Y, y * dy, (y + 1) * dy);
            double u = radius > 0 ? (pos.X - nearestX) / radius : 0;
            double v = radius > 0 ? (pos.Y - nearestY) / radius : 0;
            double weight = cell.Stock * Math.Max(0, 1 - u * u - v * v);
            if (weight <= 0) continue;
            local.Add((cell, weight));
            weightSum += weight;
        }
        if (weightSum <= 0) return;

        // The entire world stores at most one unit per wetness cell. Avoid ever summing unbounded demands.
        requested = Math.Min(requested, side * side);
        for (int i = 0; i < local.Count; i++)
        {
            var (cell, weight) = local[i];
            double need = requested * (weight / weightSum);
            cell.Claimed += need;
            local[i] = (cell, need);
        }
        claims.Add(plant.Id, new(local));
    }

    private int Index(double coordinate, double spacing) => (int)Math.Clamp(coordinate / spacing, 0, side - 1);

    internal double Uptake(RuntimeEntity plant)
    {
        if (committed) throw new InvalidOperationException("Root water exchange already committed.");
        allocated = true;
        if (!claims.TryGetValue(plant.Id, out var claim)) return 0;
        if (claim.Uptake is { } previous) return previous;

        double received = 0;
        foreach (var (cell, need) in claim.Cells)
        {
            if (need <= 0) continue;
            double share = cell.Claimed > cell.Stock ? need / cell.Claimed * cell.Stock : need;
            cell.Taken += share;
            received += share;
        }
        claim.Uptake = received;
        return received;
    }

    internal void ReturnVapor(double amount)
    {
        if (state is null || amount == 0) return;
        if (committed || !double.IsFinite(amount) || amount < 0)
            throw new InvalidOperationException("Invalid root water return.");
        vaporReturned += amount;
    }

    internal void Commit()
    {
        if (committed || state is null || grid is null) return;
        committed = true;
        foreach (var cell in grid)
            if (cell!.Taken > 0) cell.Data.Write("wetness", Math.Max(0, cell.Stock - cell.Taken));
        if (vaporReturned > 0)
        {
            state.Write("vapor", state.Read<double>("vapor") + vaporReturned);
            state.Write("transpired", state.Read<double>("transpired") + vaporReturned);
        }
    }

    private sealed class Cell(ComponentData data, double stock)
    {
        public readonly ComponentData Data = data;
        public readonly double Stock = stock;
        public double Claimed, Taken;
    }

    private sealed class ClaimData(List<(Cell Cell, double Need)> cells)
    {
        public readonly List<(Cell Cell, double Need)> Cells = cells;
        public double? Uptake;
    }
}
