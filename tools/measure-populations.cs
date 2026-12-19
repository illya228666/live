#:project ../src/ArtificialLife.Application/ArtificialLife.Application.csproj
#:property PublishAot=false

using ArtificialLife.Application;
using ArtificialLife.Packages;
using System.Globalization;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args.Length < 4)
    throw new ArgumentException("Expected CONFIG STEPS OUTPUT_PREFIX SEED... [--upgrade AT_STEP CANDIDATE_CONFIG].");
var options = RuntimeOptions.Load(args[0]);
int steps = int.Parse(args[1]);
int split = Array.IndexOf(args, "--upgrade");
if (options.Mode != RuntimeMode.WorldOnly || steps <= 0 || (split >= 0 && (split < 4 || split + 3 != args.Length)))
    throw new ArgumentException("Expected a World Only config, positive step count and at least one seed.");
int upgrade = split < 0 ? -1 : int.Parse(args[split + 1]);
var candidate = split < 0 ? null : RuntimeOptions.Load(args[split + 2]);
if (candidate is not null && (upgrade < 1 || upgrade >= steps || candidate.Mode != RuntimeMode.WorldOnly))
    throw new ArgumentException("The upgrade must be inside the run and use World Only packages.");
string prefix = Path.GetFullPath(args[2]);
Directory.CreateDirectory(Path.GetDirectoryName(prefix)!);
var seeds = args[3..(split < 0 ? args.Length : split)].Select(int.Parse).Distinct().ToArray();
Parallel.ForEach(seeds, seed =>
{
    using var file = File.Open($"{prefix}-{seed}.csv", FileMode.CreateNew, FileAccess.Write, FileShare.Read);
    using var output = new StreamWriter(file) { AutoFlush = true };
    output.WriteLine("step,plants,biomass,seeds,moths,mBorn,mDied,deliveries,boars,adults,females,litters,born,mature,starved,generation,soil,export,stock,waterError,events");
    using var start = RuntimeSessionFactory.Create(options with { WorldSeed = seed });
    Run(start, 0, candidate is null ? steps : upgrade);
    if (candidate is null) return;

    // Import only into this trial's private copy. Keep the source catalogue and original worlds immutable.
    string checkpoint = WorldCheckpoint.Save($"{prefix}-{seed}", start);
    var changed = candidate.Packages.Where(p => !start.Packages.Any(m => m.Id == p.Id && m.Version == p.Version)).ToArray();
    var catalog = new PackageCatalog(candidate.PackageRoot);
    new RuntimePackageImporter(Path.Combine(checkpoint, "packages")).Import(changed.Select(catalog.DirectoryFor).ToArray());
    using var restored = WorldCheckpoint.Open(checkpoint);
    var result = restored.Activate(new("balance", changed));
    if (!result.Accepted) throw new InvalidOperationException(result.Message);
    Run(restored, upgrade, steps);
    WorldCheckpoint.Save($"{prefix}-{seed}-after", restored);

    void Run(RuntimeSession session, int from, int end)
    {
        for (int step = from + 1; step <= end; step++)
        {
            session.AdvanceWorld();
            if (session.Fault is not null) throw new InvalidOperationException(session.Fault);
            if (step != from + 1 && step != end && step % 250 != 0) continue;
            var frame = session.Snapshot();
            var metrics = session.CaptureMetrics(e => throw new InvalidOperationException(e), frame);
            double F(string name) => metrics["flora:" + name];
            double M(string name) => metrics["pollination:" + name];
            double B(string name) => metrics["grazing:" + name];
            var adults = frame.Entities.Where(e => e.Components.TryGetValue("grazing.boar-life", out var d)
                && d.Read<bool>("mature")).ToArray();
            int females = adults.Count(e => e.Components["grazing.boar-life"].Read<bool>("female"));
            double soil = metrics["soil:organicStock"] + metrics["soil:mineralStock"];
            double stock = soil + F("biomass") + F("mineralReserve") + M("liveBodyMass") + M("liveReserve") +
                M("cargoOnBoard") + B("liveBoarMass") + B("reserveMass");
            output.WriteLine(string.Join(",", new double[] {
                step, F("plants"), F("biomass"), F("seedlings"), M("moths"), M("births"), M("deaths"),
                M("fertilizations"), B("boars"), adults.Length, females, B("conceptions"), B("births"),
                B("reachedMaturity"), B("starvationDeaths"), B("maxGeneration"), soil, B("externalizedMass"),
                stock, metrics["water-cycle:waterBalanceError"], session.EvolutionEventCount }));
        }
    }
});
