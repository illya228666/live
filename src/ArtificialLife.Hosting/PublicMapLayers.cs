using System.Globalization;
using System.Text.Json;
using ArtificialLife.Core;
using ArtificialLife.Observation;

namespace ArtificialLife.Hosting;

/// <summary>Read-only projection from one frame. New layer definitions are data for the
/// browser; the browser doesn't know module IDs, component names or field equations.</summary>
public static class PublicMapLayers
{
    private const string Plant = "flora.plant";
    private static readonly Func<RuntimeFrame, PublicMapLayer?>[] Sources =
        [Minerals, Moisture, Pollination, Temperature, Cargo, Vegetation, Shade, GrowthLimit, GrowthBalance];

    public static PublicMapLayer[] Project(RuntimeFrame frame) =>
        Sources.Select(source => source(frame)).OfType<PublicMapLayer>().ToArray();

    private static PublicMapLayer? Minerals(RuntimeFrame frame)
    {
        if (!frame.ModuleState.TryGetValue("soil", out var soil)) return null;
        var values = soil.Read<double[]?>("mineral");
        if (values is not { Length: > 0 and <= 4096 } || values.Any(value => !double.IsFinite(value) || value < 0))
            return null;
        int side = (int)Math.Sqrt(values.Length);
        if (side * side != values.Length) return null;
        return new("minerals", "Минералы", "Запас доступных минералов в каждой ячейке почвы.", "ед. массы",
            "#baed89", 0, Math.Max(1, Math.Ceiling(values.Max())), new(side, side, values));
    }

    private static PublicMapLayer? Moisture(RuntimeFrame frame)
    {
        var cells = frame.Entities.Where(e => e.Components.ContainsKey("water-cycle.ground")).ToArray();
        int side = (int)Math.Sqrt(cells.Length);
        if (side == 0 || side > 64 || side * side != cells.Length) return null;
        var values = new double[cells.Length];
        var seen = new bool[cells.Length];
        foreach (var cell in cells)
        {
            int x = (int)Math.Floor(cell.Position.X * side / frame.Width);
            int y = (int)Math.Floor(cell.Position.Y * side / frame.Height);
            if (x < 0 || x >= side || y < 0 || y >= side) return null;
            int index = y * side + x;
            double wet = cell.Components["water-cycle.ground"].Read<double>("wetness", double.NaN);
            if (seen[index] || !double.IsFinite(wet) || wet < 0 || wet > 1) return null;
            seen[index] = true;
            values[index] = 100 * wet;
        }
        return new("moisture", "Влажность", "Текущая влажность ячеек почвы, а не количество осадков.", "%",
            "#70ddff", 0, 100, new(side, side, values));
    }

    private static PublicMapLayer? Temperature(RuntimeFrame frame)
    {
        if (!frame.ModuleState.TryGetValue("temperature", out var state)) return null;
        double ambient = state.Read<double>("ambient", double.NaN);
        if (!double.IsFinite(ambient)) return null;
        var emitters = frame.Entities.Where(e => e.Components.ContainsKey("temperature.emitter"))
            .Select(e =>
            {
                var data = e.Components["temperature.emitter"];
                double radius = data.Read<double>("radius");
                double period = data.Read<double>("period");
                double strength = data.Read<double>("strength") *
                    (1 + data.Read<double>("amplitude") * Math.Sin(Math.Tau * frame.Time / period));
                return (e.Position, Radius: radius, Strength: strength);
            }).Where(e => e.Radius > 0 && double.IsFinite(e.Strength)).ToArray();
        const int side = 32;
        var values = new double[side * side];
        for (int y = 0; y < side; y++)
        for (int x = 0; x < side; x++)
        {
            var position = new Position(frame.Width * (x + .5) / side, frame.Height * (y + .5) / side);
            double temperature = ambient;
            foreach (var emitter in emitters)
            {
                double d = position.DistanceTo(emitter.Position) / emitter.Radius;
                temperature += emitter.Strength * Math.Exp(-.5 * d * d);
            }
            values[y * side + x] = temperature;
        }
        return new("temperature", "Температура", "Температура среды: фон и вклад источников тепла в этот момент.", "°C",
            "#ff9970", Math.Min(ambient, values.Min()), Math.Max(ambient + 1, Math.Ceiling(values.Max())),
            new(side, side, values, Smooth: true));
    }

    private static PublicMapLayer? Pollination(RuntimeFrame frame)
    {
        if (!frame.ModuleState.TryGetValue("pollination", out var state) ||
            !state.Read<bool>("publishesRecentDeposits")) return null;
        var markers = frame.Entities.Where(e => e.Components.ContainsKey("pollination.bloom")).Select(e =>
        {
            var data = e.Components["pollination.bloom"];
            double age = frame.Time - data.Read<double>("lastDepositAt", double.NegativeInfinity);
            double mass = data.Read<double>("lastDepositMass");
            return (Entity: e, Age: age, Mass: mass);
        }).Where(x => x.Age is >= 0 and < 16 && double.IsFinite(x.Mass) && x.Mass > 0)
          .Select(x => Marker(x.Entity, x.Mass, "#f1adff", 1 - x.Age / 16)).ToArray();
        return new("pollination", "Опыление", "Отмечены растения, которым мотылёк передал материал за последние 16 секунд мира.",
            "ед. массы", "#f1adff", 0, .04, Markers: markers);
    }

    private static PublicMapLayer? Cargo(RuntimeFrame frame)
    {
        if (!frame.ModuleState.ContainsKey("pollination") && !frame.ModuleState.ContainsKey("grazing")) return null;
        var markers = new List<PublicMapMarker>();
        foreach (var entity in frame.Entities)
        {
            Add("pollination.moth", "cargo", "#6ef3db");
            Add("grazing.animal", "reserveMass", "#ffd392");
            void Add(string component, string field, string color)
            {
                if (entity.Components.TryGetValue(component, out var data) && data.Read<double>(field) is var mass
                    && double.IsFinite(mass) && mass > 0) markers.Add(Marker(entity, mass, color));
            }
        }
        return new("cargo", "Биоматериал", "Бирюзовый: груз мотылька. Янтарный: органика, которую кабан несёт обратно в почву.",
            "ед. массы", "#6ef3db", 0, .6, Markers: [.. markers]);
    }

    private static PublicMapLayer? Vegetation(RuntimeFrame frame)
    {
        if (!frame.ModuleState.ContainsKey("flora")) return null;
        const int side = 16;
        double cellWidth = frame.Width / side, cellHeight = frame.Height / side;
        double conversion = 100 / (cellWidth * cellHeight);
        if (!double.IsFinite(conversion) || conversion <= 0) return null;
        var values = new double[side * side];
        foreach (var entity in frame.Entities)
        {
            if (!entity.Components.TryGetValue(Plant, out var plant) ||
                !TryReadNumber(plant, "biomass", out var biomass) || biomass <= 0 ||
                !double.IsFinite(entity.Position.X) || !double.IsFinite(entity.Position.Y) ||
                entity.Position.X < 0 || entity.Position.X > frame.Width ||
                entity.Position.Y < 0 || entity.Position.Y > frame.Height)
                continue;
            int x = Math.Min(side - 1, (int)(entity.Position.X / cellWidth));
            int y = Math.Min(side - 1, (int)(entity.Position.Y / cellHeight));
            values[y * side + x] += biomass;
        }
        for (int i = 0; i < values.Length; i++)
        {
            values[i] *= conversion;
            if (!double.IsFinite(values[i])) return null;
        }
        return new("vegetation", "Растительность",
            "Плотность живой растительной массы. Яркие ячейки показывают, где она скапливается; шкала постоянна, даже если карта меняет размер.",
            "ед. массы на 100 кв. ед.", "#55f29f", 0, 6, new(side, side, values));
    }

    private static PublicMapLayer? Shade(RuntimeFrame frame)
    {
        if (!frame.ModuleState.TryGetValue("flora", out var flora) ||
            !flora.Values.TryGetValue("canopyEnabled", out var enabled) || enabled.ValueKind != JsonValueKind.True)
            return null;
        var markers = new List<PublicMapMarker>();
        foreach (var entity in frame.Entities)
        {
            if (!entity.Components.TryGetValue(Plant, out var plant) ||
                !TryReadNumber(plant, "lightShare", out var share) || share is < 0 or >= 1)
                continue;
            double loss = 100 * (1 - share);
            string color = loss >= 50 ? "#ff855c" : "#ffd46a";
            markers.Add(Marker(entity, loss, color));
        }
        return new("canopy-shade", "Затенение",
            "Потеря света у растений от соседей. Крупнее кольцо — сильнее затенение; оранжевые кольца означают потерю от 50%. Пустые участки не измеряются.",
            "%", "#ffd46a", 0, 100, Markers: [.. markers]);
    }

    private static bool ResourceGrowthEnabled(RuntimeFrame frame) =>
        frame.ModuleState.TryGetValue("flora", out var flora) &&
        flora.Values.TryGetValue("resourceGrowthEnabled", out var enabled) &&
        enabled.ValueKind == JsonValueKind.True;

    private static PublicMapLayer? GrowthLimit(RuntimeFrame frame)
    {
        if (!ResourceGrowthEnabled(frame)) return null;
        var markers = new List<PublicMapMarker>();
        foreach (var entity in frame.Entities)
        {
            if (!entity.Components.TryGetValue(Plant, out var plant) ||
                !plant.Values.TryGetValue("growthLimit", out var limit) ||
                limit.ValueKind != JsonValueKind.String)
                continue;
            string? color = limit.GetString() switch
            {
                "water" => "#58c9ff",
                "minerals" => "#b1ee71",
                "light" => "#ffe171",
                "temperature" => "#ff7963",
                "capacity" => "#ceabff",
                _ => null
            };
            if (color is not null) markers.Add(Marker(entity, 1, color));
        }
        return new("growth-limit", "Что тормозит рост",
            "Главное ограничение для каждого растения: голубой — вода, зелёный — минералы, жёлтый — свет, коралловый — температура, сиреневый — предел размера.",
            "", "#58c9ff", 0, 1, Markers: [.. markers]);
    }

    private static PublicMapLayer? GrowthBalance(RuntimeFrame frame)
    {
        if (!ResourceGrowthEnabled(frame)) return null;
        var markers = new List<PublicMapMarker>();
        foreach (var entity in frame.Entities)
        {
            if (!entity.Components.TryGetValue(Plant, out var plant) ||
                !TryReadNumber(plant, "netGrowthPerSecond", out var rate) || rate == 0)
                continue;
            markers.Add(Marker(entity, Math.Abs(rate), rate > 0 ? "#65efa6" : "#ff876c"));
        }
        return new("growth-balance", "Рост и потери",
            "Чистое изменение биомассы: зелёные растения набирают массу, коралловые теряют. Размер отметки показывает скорость; без изменения отметки нет.",
            "ед. массы/с", "#65efa6", 0, .05, Markers: [.. markers]);
    }

    private static bool TryReadNumber(ComponentSnapshot component, string key, out double result)
    {
        result = 0;
        return component.Values.TryGetValue(key, out var value) && value.ValueKind == JsonValueKind.Number &&
            value.TryGetDouble(out result) && double.IsFinite(result);
    }

    private static PublicMapMarker Marker(EntitySnapshot entity, double value, string color, double opacity = 1) =>
        new(entity.Id.ToString(CultureInfo.InvariantCulture), value, color, opacity);
}
