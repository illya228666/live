using System.Reflection;
using System.Text.Json;
using ArtificialLife.Application;
using ArtificialLife.Core;
using Xunit;

namespace ArtificialLife.Tests;

public sealed class BoarLifecycleTests(ITestOutputHelper output)
{
    private const string Life = "grazing.boar-life";
    private static readonly PackageReference Candidate = new("grazing", "1.2.0");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OneTimeReintroductionDebitsOnlyAvailableForageAndSurvivesRestore(bool enough)
    {
        using var packages = NewCatalogue();
        using var world = Start(packages, seed: 1, rich: enough, withSoil: true);
        foreach (var boar in Animals(world)) boar.Require(Life).Write("diesAt", 0.0);
        world.AdvanceWorld();
        Assert.Empty(Animals(world));
        var catalog = new PackageCatalog(packages.Options.PackageRoot);
        var upgrade = new PackageReference("grazing", "2.0.0");
        var manifest = catalog.Read(Candidate) with
        {
            Version = upgrade.Version,
            Settings = JsonSerializer.SerializeToElement(new
            {
                boarLifecycle = true, nutrientReturnFraction = .5, boarMassScale = .13,
                reintroduceFromForage = true, firstGrazingSeconds = 25, maximumLitter = 4,
                minimumForage = .23, leanForage = .155, maternalRecoverySeconds = 660
            })
        };
        string target = catalog.DirectoryFor(upgrade);
        Directory.CreateDirectory(target);
        GardenTests.GardenPackages.CopyLogic(catalog.DirectoryFor(Candidate), target, manifest);
        WorldCheckpoint.Atomic(Path.Combine(target, "module.json"), manifest);
        var result = world.Activate(new("balance", [upgrade]));
        Assert.True(result.Accepted, result.Message);
        double Forage() => State(world).Entities.Where(e => e.Components.ContainsKey("flora.plant"))
            .Sum(e => e.Require("flora.plant").Read<double>("biomass"));
        double before = Forage();
        world.AdvanceWorld();
        double released = world.CaptureMetrics()["grazing:reintroductionMass"];
        Assert.Equal(enough ? 4 : 0, Animals(world).Length);
        Assert.Equal(before - Forage(), released, 10);
        Assert.Equal(world.CaptureMetrics()["grazing:liveBoarMass"], released, 10);
        AssertBalance(world);
        GardenTests.AssertExactContinuation(world);
        Assert.Equal(released, world.CaptureMetrics()["grazing:reintroductionMass"]);
        if (enough) Assert.True(world.CaptureMetrics()["grazing:consumedMass"] > 0);
        Assert.Equal(0, world.CaptureMetrics()["grazing:externalizedMass"]);
        AssertBalance(world);
    }

    [Fact]
    public void FreshWorldWithBothPackagesCreatesTheFoundingPairOnItsFirstStep()
    {
        using var packages = NewCatalogue();
        using var world = new RuntimeSession(packages.Options with
        {
            Packages = [.. packages.Options.Packages, new("flora", "1.0.0"), Candidate]
        });
        world.AdvanceWorld();
        Assert.Null(world.Fault);
        Assert.Equal(2, Animals(world).Length);
        Assert.Equal(1, world.CaptureMetrics()["grazing:founderArrivals"]);
    }

    [Fact]
    public void FoodRichWorldProducesGrandchildrenWithinTheTargetWindow()
    {
        using var packages = NewCatalogue();
        var grandchildTimes = new List<int>();
        for (int seed = 1; seed <= 20; seed++)
        {
            using var world = Start(packages, seed);
            for (int i = 10; i <= 2400; i += 10)
            {
                for (int step = 0; step < 10; step++) world.AdvanceWorld();
                if (world.Snapshot().ModuleState["grazing"].Read<int>("maxGeneration") < 2) continue;
                grandchildTimes.Add(i);
                break;
            }
            Assert.Null(world.Fault);
            AssertBalance(world);
        }
        output.WriteLine($"First grandchildren in {grandchildTimes.Count}/20 runs: {string.Join(", ", grandchildTimes)} model seconds.");
        Assert.True(grandchildTimes.Count(t => t is >= 1200 and <= 2400) >= 16,
            "First grandchildren in model seconds: " + string.Join(", ", grandchildTimes));
    }

    [Fact]
    public void HotUpgradeAddsOneFounderAndCheckpointRepeatsThePregnancy()
    {
        using var packages = NewCatalogue();
        using var world = Start(packages, seed: 1, legacy: true, withSoil: true);
        var before = Assert.Single(world.Snapshot().Entities, e => e.Components.ContainsKey("wildlife.boar"));
        var activation = world.Activate(new("lifecycle", [Candidate]));
        Assert.True(activation.Accepted, activation.Message);
        var original = Assert.Single(world.Snapshot().Entities, e => e.Id == before.Id);
        Assert.Equal(before.Position, original.Position);
        Assert.Equal(JsonSerializer.Serialize(before.Components["grazing.animal"]),
            JsonSerializer.Serialize(original.Components["grazing.animal"]));
        Assert.True(world.Activate(new("repeated", [Candidate])).Accepted);
        Assert.Equal(1, world.CaptureMetrics()["grazing:founderArrivals"]);
        AdvanceUntil(world, "pregnancies");
        Assert.Equal(1, world.CaptureMetrics()["grazing:pregnancies"]);
        string checkpoint = Path.Combine(Path.GetTempPath(), "live-boars-" + Guid.NewGuid().ToString("N"));
        try
        {
            WorldCheckpoint.Save(checkpoint, world);
            using var restored = WorldCheckpoint.Open(checkpoint);
            for (int i = 0; i < 300; i++)
            {
                world.AdvanceWorld();
                restored.AdvanceWorld();
            }
            Assert.Equal(world.Snapshot(), restored.Snapshot());
            Assert.True(world.CaptureMetrics()["grazing:births"] >= 2);
            Assert.True(world.CaptureMetrics()["grazing:nursedMass"] > 0);
            Assert.True(world.CaptureMetrics()["grazing:lifecycleReturnedMass"] > 0);
            AssertBalance(world);
            Assert.All(restored.Snapshot().Entities.Where(e => e.Components.TryGetValue(Life, out var life) && life.Read<long>("mother") != 0),
                piglet =>
                {
                    Assert.Equal(before.Id, piglet.Components[Life].Read<long>("mother"));
                    Assert.NotEqual(0, piglet.Components[Life].Read<long>("father"));
                    Assert.InRange(piglet.Components["wildlife.boar"].Read<double>("bodyScale"), 0.25, 0.99);
                });
        }
        finally { Directory.Delete(checkpoint, true); }
    }

    [Fact]
    public void FoodShortageCausesStarvationAndExtinctionDoesNotReseed()
    {
        using var packages = NewCatalogue();
        using var world = Start(packages, seed: 1, rich: false);
        for (int i = 0; i < 2000; i++) world.AdvanceWorld();
        var metrics = world.CaptureMetrics();
        Assert.Equal(0, metrics["grazing:conceptions"]);
        Assert.Equal(0, metrics["grazing:reachedMaturity"]);
        Assert.True(metrics["grazing:starvationDeaths"] >= 2);
        Assert.DoesNotContain(world.Snapshot().Entities, e => e.Components.ContainsKey(Life));
        Assert.True(world.Activate(new("repeated", [Candidate])).Accepted);
        Assert.DoesNotContain(world.Snapshot().Entities, e => e.Components.ContainsKey(Life));
        AssertBalance(world);
    }

    [Fact]
    public void APartnerPrefersUnrelatedAdultsAndCanPairWithKinInTheirAbsence()
    {
        using var packages = NewCatalogue();
        foreach (bool unrelatedAvailable in new[] { true, false })
        {
            using var world = Start(packages, seed: 2, initialCount: 3);
            var animals = Animals(world);
            var close = animals[0].Require(Life);
            var male = animals[1].Require(Life);
            var unrelated = animals[2].Require(Life);
            foreach (var boar in animals) boar.Require(Life).Write("hasFed", true);
            close.Write("mother", 999L);
            male.Write("mother", 999L);
            Place(animals[0], new(24, 24));
            Place(animals[1], new(24.5, 24));
            Place(animals[2], new(27, 24));
            if (!unrelatedAvailable) unrelated.Write("energy", 0.1);
            world.AdvanceWorld();
            Assert.Equal(unrelatedAvailable, unrelated.Values.ContainsKey("dueAt"));
            Assert.Equal(!unrelatedAvailable, close.Values.ContainsKey("dueAt"));
        }
    }

    [Fact]
    public void AFixedMaternalBudgetProvidesThreeTimesAsMuchToEachOfTwoPigletsAsToEachOfSix()
    {
        using var packages = NewCatalogue();
        foreach (int trait in new[] { 0, 1 })
        {
            using var world = Start(packages, seed: 3);
            var parents = Animals(world);
            foreach (var parent in parents)
            {
                Place(parent, new(24, 24));
                parent.Require(Life).Write("hasFed", true);
            }
            parents[0].Require(Life).Write("genes", new double[] { trait, trait, 0.2, 0.25 });
            parents[1].Require(Life).Write("genes", new double[] { trait, trait, 0.8, 0.85 });
            world.AdvanceWorld();
            Assert.True(parents[0].Require(Life).Values.ContainsKey("dueAt"));
            for (int step = 0; step < 240; step++) world.AdvanceWorld();
            var piglets = Animals(world).Where(e => e.Require(Life).Read<long>("mother") == parents[0].Id).ToArray();
            int count = 2 + 4 * trait;
            Assert.Equal(count, piglets.Length);
            foreach (var piglet in piglets)
            {
                var life = piglet.Require(Life);
                Assert.Equal(1.0 / count, life.Read<double>("bodyMass") + life.Read<double>("energy"), 12);
                Assert.Equal(parents[1].Id, life.Read<long>("father"));
                var inherited = life.Read<double[]>("genes");
                Assert.InRange(inherited[0], Math.Max(0, trait - 0.15), Math.Min(1, trait + 0.15));
                Assert.InRange(inherited[1], Math.Max(0, trait - 0.15), Math.Min(1, trait + 0.15));
                Assert.InRange(inherited[2], 0.05, 0.40);
                Assert.InRange(inherited[3], 0.65, 1);
            }
            AssertBalance(world);
        }
    }

    [Theory]
    [InlineData(30)]
    [InlineData(75)]
    public void AnOrphanCanGrazeOnlyAfterTheFirstMinute(int ageAtLoss)
    {
        using var packages = NewCatalogue();
        using var world = Start(packages, seed: 1);
        AdvanceUntil(world, "births");
        for (int step = 0; step < ageAtLoss; step++) world.AdvanceWorld();
        var animals = Animals(world);
        var mother = animals[0];
        var piglet = animals.First(e => e.Require(Life).Read<long>("mother") == mother.Id);
        mother.Require(Life).Write("diesAt", 0.0);
        var before = world.CaptureMetrics()["grazing:nursedMass"];
        var plant = State(world).Entities.First(e => e.Components.ContainsKey("flora.plant"));
        plant.Require("flora.plant").Write("biomass", 1.0);
        Place(piglet, plant.Position);
        piglet.Require("grazing.animal").Write("biteInSeconds", 0.0);
        var life = piglet.Require(Life);
        life.Write("energy", 0.05);
        world.AdvanceWorld();
        Assert.Equal(before, world.CaptureMetrics()["grazing:nursedMass"]);
        Assert.Equal(ageAtLoss >= 60, life.Read<double>("energy") > 0.05);
        Assert.Contains(piglet, Animals(world));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LongerSearchCoversMoreGroundAndCostsMore(bool rich)
    {
        using var packages = NewCatalogue();
        var observations = new List<(double Distance, double Cost, double Mature)>();
        foreach (double trait in new[] { 0.0, 1.0 })
        {
            using var world = Start(packages, seed: 2, rich: rich, sparse: !rich);
            foreach (var animal in Animals(world))
                animal.Require(Life).Write("genes", new[] { 0.55, 0.70, trait, trait });
            for (int step = 0; step < 1500; step++) world.AdvanceWorld();
            var metrics = world.CaptureMetrics();
            observations.Add((metrics["grazing:searchTravel"], metrics["grazing:searchCost"], metrics["grazing:reachedMaturity"]));
        }
        output.WriteLine($"Dense={rich}. Short, long (distance, cost, mature): {string.Join(", ", observations)}");
        Assert.True(observations[1].Distance > observations[0].Distance);
        Assert.True(observations[1].Cost > observations[0].Cost);
    }

    private static RuntimeWorld State(RuntimeSession session) => (RuntimeWorld)typeof(RuntimeSession)
        .GetField("world", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(session)!;

    private static RuntimeEntity[] Animals(RuntimeSession session) =>
        State(session).Entities.Where(e => e.Components.ContainsKey(Life)).ToArray();

    private static void AdvanceUntil(RuntimeSession session, string counter)
    {
        for (int step = 0; step < 1200; step++)
        {
            session.AdvanceWorld();
            if (State(session).State("grazing").Read<long>(counter) > 0) return;
            if (counter == "pregnancies" && Animals(session).Any(e => e.Require(Life).Values.ContainsKey("dueAt"))) return;
        }
        Assert.Fail($"The state {counter} did not occur within 1200 simulated seconds.");
    }

    private static void Place(RuntimeEntity animal, Position position)
    {
        animal.Position = position;
        animal.Require("wildlife.boar").Write("pace", 0.0);
    }

    private static void AssertBalance(RuntimeSession world)
    {
        var metrics = world.CaptureMetrics();
        double Metric(string name) => metrics["grazing:" + name];
        Assert.Equal(Metric("consumedMass"), Metric("returnedMass") + Metric("externalizedMass") +
            Metric("reserveMass") + Metric("assimilatedMass"), 8);
        Assert.Equal(Metric("founderMass") + Metric("assimilatedMass"), Metric("liveBoarMass") +
            Metric("lifecycleReturnedMass") + Metric("lifecycleExternalizedMass"), 8);
        Assert.Equal(Metric("founders") + Metric("births") - Metric("ageDeaths") - Metric("starvationDeaths"),
            world.Snapshot().Entities.Count(e => e.Components.ContainsKey(Life)));
    }

    private static GardenTests.GardenPackages NewCatalogue()
    {
        var packages = new GardenTests.GardenPackages(legacyFloraType: typeof(BoarForageFixture));
        var catalogue = new PackageCatalog(packages.Options.PackageRoot);
        var fixture = new PackageReference("flora", "1.0.0");
        WorldCheckpoint.Atomic(Path.Combine(catalogue.DirectoryFor(fixture), "module.json"),
            catalogue.Read(fixture) with { Provides = ["flora", "flora.soil-exchange"] });
        var old = new PackageReference("grazing", "1.0.0");
        var candidate = catalogue.Read(old) with
        {
            Version = Candidate.Version,
            Requires = ["flora", "wildlife"],
            Schemas = new() { ["grazing.animal"] = 1, ["grazing.scar"] = 1, [Life] = 1 },
            Settings = JsonSerializer.SerializeToElement(new { nutrientReturnFraction = 0.5, boarLifecycle = true })
        };
        string destination = catalogue.DirectoryFor(Candidate);
        Directory.CreateDirectory(destination);
        GardenTests.GardenPackages.CopyLogic(catalogue.DirectoryFor(old), destination, candidate);
        WorldCheckpoint.Atomic(Path.Combine(destination, "module.json"), candidate);
        return packages;
    }

    private static RuntimeSession Start(GardenTests.GardenPackages packages, int seed, bool rich = true,
        bool legacy = false, bool withSoil = false, int initialCount = 1, bool sparse = false)
    {
        var options = packages.Options with
        {
            World = new() { Width = 48, Height = 48, TimeStep = 1 },
            WorldSeed = seed,
            Settings = new()
            {
                ["flora"] = JsonSerializer.SerializeToElement(new { rich, sparse }),
                ["wildlife"] = JsonSerializer.SerializeToElement(new { initialCount })
            }
        };
        var world = new RuntimeSession(options);
        var installed = new List<PackageReference> { new("flora", "1.0.0"), legacy ? new("grazing", "1.0.0") : Candidate };
        if (withSoil) installed.Add(new("soil", "1.0.0"));
        var result = world.Activate(new("boars", [.. installed]));
        Assert.True(result.Accepted, result.Message);
        return world;
    }
}

public sealed class BoarForageFixture : IRuntimeModule
{
    private bool rich;
    private bool sparse;

    public void Register(ModuleBuilder builder)
    {
        rich = builder.Settings.Boolean("rich");
        sparse = builder.Settings.Boolean("sparse");
        builder.Components.Add(new("flora.plant", 1, (_, _) => false, (_, _, _) => { }));
        builder.Systems.Add(new("flora.grow", world =>
        {
            foreach (var plant in world.Entities.Where(e => e.Components.ContainsKey("flora.plant")))
            {
                var data = plant.Require("flora.plant");
                double mass = data.Read<double>("biomass");
                if (mass < 1) data.Write("biomass", Math.Min(1, mass + 0.018 * world.Options.TimeStep));
            }
        }, []));
    }

    public void Migrate(RuntimeWorld world, ModuleManifest? previous)
    {
        if ((!rich && !sparse) || previous is not null) return;
        for (int x = 4; x < world.Options.Width; x += 8)
        for (int y = 4; y < world.Options.Height; y += 8)
        {
            if (sparse && (x is > 12 and < 36 || y is > 12 and < 36)) continue;
            var plant = world.CreateEntity(new(x, y));
            plant.Components.Add("flora.plant", new());
            plant.Require("flora.plant").Write("biomass", 1.0);
        }
    }
}
