#:project ../src/ArtificialLife.Application/ArtificialLife.Application.csproj
#:property PublishAot=false

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using ArtificialLife.Application;
using ArtificialLife.Core;

if (args.Length is not (4 or 7))
    throw new ArgumentException("Expected CONFIG SEED STEPS MODE [MAINTENANCE ROOT_RADIUS SEED_SPACING].");

var options = RuntimeOptions.Load(args[0]);
int seed = int.Parse(args[1], CultureInfo.InvariantCulture);
int steps = int.Parse(args[2], CultureInfo.InvariantCulture);
string mode = args[3];
if (args.Length != (mode == "candidate" ? 7 : 4))
    throw new ArgumentException("Only candidate mode takes maintenance, root radius, and seed spacing arguments.");
const int sampleInterval = 100;
if (steps < sampleInterval || steps % sampleInterval != 0)
    throw new ArgumentException("Steps must be a positive multiple of 100.");

var flora = JsonNode.Parse(options.Settings["flora"].GetRawText())!.AsObject();
if (mode is "standard" or "control")
{
    flora.Remove("maintenancePerSecond");
    flora.Remove("rootRadius");
    flora.Remove("seedSpacing");
    if (mode == "standard") flora.Remove("initialPlantCount");
}
else if (mode == "candidate")
{
    flora["maintenancePerSecond"] = double.Parse(args[4], CultureInfo.InvariantCulture);
    flora["rootRadius"] = double.Parse(args[5], CultureInfo.InvariantCulture);
    flora["seedSpacing"] = double.Parse(args[6], CultureInfo.InvariantCulture);
}
else if (mode != "profile")
{
    throw new ArgumentException("Expected standard, control, candidate with parameters, or profile.");
}
options.Settings["flora"] = JsonSerializer.SerializeToElement(flora);

using var session = RuntimeSessionFactory.Create(options with { WorldSeed = seed });
WriteSample();
for (int i = 1; i <= steps; i++)
{
    session.AdvanceWorld();
    if (session.Fault is not null) throw new InvalidOperationException(session.Fault);
    if (i % sampleInterval == 0) WriteSample();
}

void WriteSample()
{
    var frame = session.Snapshot();
    var plants = frame.Entities.Where(entity => entity.Components.ContainsKey("flora.plant"))
        .Select(entity => (entity.Position, Mass: entity.Components["flora.plant"].Read<double>("biomass"))).ToArray();
    var moths = frame.Entities.Where(entity => entity.Components.ContainsKey("pollination.moth")).ToArray();
    var boars = frame.Entities.Where(entity => entity.Components.ContainsKey("grazing.boar-life")).ToArray();
    var pollination = frame.ModuleState["pollination"];
    var grazing = frame.ModuleState["grazing"];
    int mothsWithFood = moths.Count(moth => plants.Any(plant => plant.Mass >= 0.75 && plant.Position.DistanceTo(moth.Position) <= 18));
    int boarsWithFood = boars.Count(boar => plants.Any(plant => plant.Mass >= 0.45 && plant.Position.DistanceTo(boar.Position) <= 32));
    Console.WriteLine(JsonSerializer.Serialize(new
    {
        seed,
        mode,
        frame.Age,
        frame.Time,
        plantCount = plants.Length,
        plantBiomass = plants.Sum(plant => plant.Mass),
        exhaustionDeaths = frame.ModuleState["flora"].Read<long>("exhaustionDeaths"),
        moths = moths.Length,
        mothsWithFood,
        mothFoodEaten = pollination.Read<double>("cargoConsumed"),
        mothBirths = pollination.Read<long>("births"),
        mothDeaths = pollination.Read<long>("deaths"),
        boars = boars.Length,
        boarsWithFood,
        boarFoodEaten = grazing.Read<double>("assimilatedMass"),
        boarBirths = grazing.Read<long>("births"),
        boarStarvationDeaths = grazing.Read<long>("starvationDeaths")
    }));
}
