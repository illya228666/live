using System.Text.Json;
using ArtificialLife.Core;

namespace ArtificialLife.Modules.Evolution;

/// <summary>Local transport through inherited connections. Stock and tissue share the species' existing mass ledger.</summary>
internal static class BodyGrowth
{
    internal static BodyDevelopment Advance(RuntimeWorld world, RuntimeEntity entity, double totalMass, double energy)
    {
        var genome = EvolutionData.Read(entity);
        if (genome?.Parts is not { } plan || world.Service<PartCatalogue>() is not { } catalogue)
            return new(totalMass, 0, 0);
        var component = entity.Require(EvolutionData.Component);
        var parts = plan.Where(p => p.Size > 0).OrderBy(p => p.Key, StringComparer.Ordinal).ToArray();
        if (parts.Length == 0)
        {
            component.Write("parts", JsonSerializer.SerializeToElement(Array.Empty<DevelopedPart>()));
            return new(totalMass, 0, 0);
        }
        double redistribution = Math.Clamp(genome.Value("growth.redistribution"), 0, 1);
        double initialSize = parts.Sum(p => p.Size);
        double[] weights = parts.Select(p => p.Size * (p.Key.StartsWith("part-", StringComparison.Ordinal) ? 1 + redistribution : 1)).ToArray();
        double sum = weights.Sum();
        var nodes = component.Values.TryGetValue("body", out var body)
            ? body.Deserialize<BodyNode[]>()!.ToDictionary(n => n.Key, StringComparer.Ordinal)
            : parts.ToDictionary(p => p.Key, p => new BodyNode(p.Key, totalMass * p.Size / initialSize, 0), StringComparer.Ordinal);
        var tissue = parts.Select(p => nodes.GetValueOrDefault(p.Key)?.Mass ?? 0).ToArray();
        var stock = parts.Select(p => nodes.GetValueOrDefault(p.Key)?.Stock ?? 0).ToArray();
        double nominalStageMass = Math.Min(totalMass, genome.NominalMass);
        var targets = weights.Select(weight => nominalStageMass * weight * initialSize / sum).ToArray();
        double stored = tissue.Sum() + stock.Sum();
        int intake = Array.FindIndex(parts, p => p.Attachment is null);
        if (intake < 0) intake = 0;
        if (stored > totalMass && stored > 0)
        {
            double ratio = totalMass / stored;
            for (int i = 0; i < parts.Length; i++) { tissue[i] *= ratio; stock[i] *= ratio; }
        }
        else stock[intake] += Math.Max(0, totalMass - stored);

        double spent = 0, loss = 0;
        double recycling = Math.Clamp(genome.Value("growth.recycling"), 0, 1);
        // A donor can release tissue even in a well-fed organism. Recovered material remains local.
        for (int i = 0; i < parts.Length; i++)
        {
            double surplus = Math.Max(0, tissue[i] - targets[i]);
            double removed = Math.Min(Math.Min(surplus, recycling * totalMass * .01 * world.Options.TimeStep),
                Math.Max(0, energy - spent) / .2);
            tissue[i] -= removed;
            stock[i] += removed * .8;
            spent += removed * .2;
            loss += removed * .2;
        }
        var byKey = parts.Select((p, i) => (p.Key, i)).ToDictionary(x => x.Key, x => x.i, StringComparer.Ordinal);
        var transfers = new List<(int Source, int Destination, double Amount)>();
        for (int i = 0; i < parts.Length; i++)
        {
            if (parts[i].Attachment is not string key || !byKey.TryGetValue(key, out int parent) || parent == i) continue;
            double difference = stock[parent] / Math.Max(.000001, targets[parent]) - stock[i] / Math.Max(.000001, targets[i]);
            int source = difference >= 0 ? parent : i;
            int destination = difference >= 0 ? i : parent;
            transfers.Add((source, destination, Math.Min(stock[source], Math.Min(1, Math.Abs(difference)) *
                parts[i].Conductance * totalMass * .1 * world.Options.TimeStep)));
        }
        var demand = new double[parts.Length];
        foreach (var transfer in transfers) demand[transfer.Source] += transfer.Amount;
        var offers = transfers.Select(transfer => (transfer.Source, transfer.Destination,
            Amount: transfer.Amount * Math.Min(1, stock[transfer.Source] / Math.Max(1e-20, demand[transfer.Source])))).ToArray();
        var incoming = new double[parts.Length];
        foreach (var offer in offers) incoming[offer.Destination] += offer.Amount;
        var delta = new double[parts.Length];
        foreach (var transfer in offers)
        {
            double free = Math.Max(0, targets[transfer.Destination] - stock[transfer.Destination]);
            double amount = transfer.Amount * Math.Min(1, free / Math.Max(1e-20, incoming[transfer.Destination]));
            delta[transfer.Source] -= amount;
            delta[transfer.Destination] += amount;
        }
        for (int i = 0; i < parts.Length; i++)
        {
            stock[i] = Math.Max(0, stock[i] + delta[i]);
            double growth = Math.Min(stock[i], Math.Max(0, targets[i] - tissue[i]));
            tissue[i] += growth;
            stock[i] -= growth;
        }
        var result = parts.Select((p, i) => new BodyNode(p.Key, tissue[i], stock[i])).ToArray();
        var visible = parts.Select((p, i) =>
        {
            var definition = catalogue.Parts.Single(d => d.Key == p.Kind);
            double size = p.Size * Math.Min(1, tissue[i] / Math.Max(.000001, targets[i]));
            return new DevelopedPart(p.Key, p.Kind, definition.Shape, definition.Color, size, tissue[i], p.Attachment);
        }).ToArray();
        component.Write("body", JsonSerializer.SerializeToElement(result));
        component.Write("parts", JsonSerializer.SerializeToElement(visible));
        return new(totalMass - loss, spent, loss);
    }
}
