using System.Text.Json;
using ArtificialLife.Core;

namespace ArtificialLife.Modules.Evolution;

/// <summary>Attachment depends on physical contact, retaining force and available fibres.</summary>
internal static class BodyContacts
{
    internal static void Advance(RuntimeWorld world)
    {
        var bodies = world.Entities.Where(e => e.Components.TryGetValue(EvolutionData.Component, out var data) &&
            data.Values.ContainsKey("parts")).ToArray();
        if (bodies.Length == 0 || world.Service<PartCatalogue>() is not { } catalog) return;
        var definitions = catalog.Parts.ToDictionary(p => p.Key, StringComparer.Ordinal);
        var physical = bodies.ToDictionary(e => e.Id, e => e.Require(EvolutionData.Component)
            .Read<JsonElement>("parts").Deserialize<DevelopedPart[]>()!);
        var mass = physical.ToDictionary(p => p.Key, p => p.Value.Sum(part => part.Mass));
        var fibres = physical.ToDictionary(p => p.Key, p => p.Value.Sum(part => part.Size * definitions[part.Kind].Fibres));
        var byId = bodies.ToDictionary(e => e.Id);
        var cells = bodies.Where(e => fibres[e.Id] > 0).ToLookup(e =>
            ((int)Math.Floor(e.Position.X), (int)Math.Floor(e.Position.Y)));
        foreach (var entity in bodies)
        {
            double hook = physical[entity.Id].Sum(part => part.Size * definitions[part.Kind].Hook);
            var data = entity.Require(EvolutionData.Component);
            long attached = data.Read<long>("attachedTo");
            if (hook > 0 && byId.TryGetValue(attached, out var carrier) && mass[carrier.Id] > mass[entity.Id] &&
                fibres[carrier.Id] * hook >= mass[entity.Id] * .1)
            {
                if (world.Time < data.Read<double>("attachedUntil"))
                {
                    entity.Position = carrier.Position;
                    continue;
                }
            }
            data.Values.Remove("attachedTo");
            if (hook <= 0 || world.Time < data.Read<double>("attachmentCooldown")) continue;
            int x = (int)Math.Floor(entity.Position.X), y = (int)Math.Floor(entity.Position.Y);
            RuntimeEntity? target = null;
            double distance = double.MaxValue;
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            foreach (var candidate in cells[(x + dx, y + dy)])
            {
                if (candidate.Id == entity.Id || mass[candidate.Id] <= mass[entity.Id] ||
                    fibres[candidate.Id] * hook < mass[entity.Id] * .1) continue;
                double gap = entity.Position.DistanceTo(candidate.Position);
                if (gap > Math.Min(1, .2 + hook) || gap > distance ||
                    gap == distance && target is not null && candidate.Id > target.Id) continue;
                target = candidate;
                distance = gap;
            }
            if (target is null) continue;
            data.Write("attachedTo", target.Id);
            data.Write("attachedUntil", world.Time + 1 + 20 * hook * fibres[target.Id]);
            data.Write("attachmentCooldown", world.Time + 2 + 20 * hook * fibres[target.Id]);
        }
    }
}
