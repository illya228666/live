using System.Security.Cryptography;
using System.Reflection;
using System.Text.Json;
using ArtificialLife.Application;
using ArtificialLife.Core;
using ArtificialLife.Modules.Evolution;
using Xunit;

namespace ArtificialLife.Tests;

public sealed class EvolutionTests
{
    [Fact]
    public void CompleteArchivePagesSurvivePruningAndAnAppendedTail()
    {
        using var packages = new GardenTests.GardenPackages();
        using var session = new RuntimeSession(packages.Options);
        var world = (RuntimeWorld)typeof(RuntimeSession).GetField("world", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(session)!;
        for (int i = 1; i <= 4200; i++) world.EvolutionHistory.Add(new(i, 0, "population", "test", [1]));
        string directory = Path.Combine(packages.Options.PackageRoot, "archive-reuse");
        var cache = new WorldCheckpoint.ArchiveCache();
        string first = WorldCheckpoint.Save(directory, session, cache);
        for (int i = 4201; i <= 4400; i++) world.EvolutionHistory.Add(new(i, 0, "population", "test", [1]));
        string second = WorldCheckpoint.Save(directory, session, cache);
        Assert.Equal(WorldCheckpoint.Read(first).EvolutionArchive![0], WorldCheckpoint.Read(second).EvolutionArchive![0]);
        Directory.Delete(first, recursive: true);
        Assert.Equal(4400, WorldCheckpoint.Read(second).World.EvolutionHistory.Count);
        Assert.Equal(4400, WorldCheckpoint.Read(directory).World.EvolutionHistory[^1].Number);
    }

    [Fact]
    public void CensusFrontierMatchesFullScanAcrossExtinctionAndReappearance()
    {
        var world = new RuntimeWorld();
        var module = new RuntimeEvolution();
        var builder = new ModuleBuilder(new("evolution", "test", 1, "", ""), new TypeRegistry(8), new TypeRegistry(8));
        module.Register(builder);
        module.Migrate(world, null);
        var first = world.CreateEntity(new(1, 1));
        var genome = module.Founder(world, first, new("test", [new("length", 0, 1, .5, .5, .1)]));
        var census = builder.Finalizers.Last();
        census(world);
        world.Entities.Remove(first);
        census(world);
        var copy = world.Copy();
        for (int i = 0; i < 3; i++)
        {
            if (i == 1)
            {
                module.Founder(world, world.CreateEntity(new(3, 3)), genome);
                module.Founder(copy, copy.CreateEntity(new(3, 3)), genome);
            }
            copy.State("evolution").Values.Remove("censusFrontier");
            copy.State("evolution").Values.Remove("censusThrough");
            census(world);
            census(copy);
            Assert.Equal(JsonSerializer.Serialize(copy.EvolutionHistory), JsonSerializer.Serialize(world.EvolutionHistory));
            Assert.Equal(copy.State("evolution").Read<int>("count:1"), world.State("evolution").Read<int>("count:1"));
        }
    }

    private static RuntimeEvolution Setup(RuntimeWorld world, double probability = 0, double threshold = .1)
    {
        var module = new RuntimeEvolution();
        var builder = new ModuleBuilder(new("evolution", "test", 1, "", "")
        {
            Settings = JsonSerializer.SerializeToElement(new { mutationProbability = probability, branchThreshold = threshold })
        }, new TypeRegistry(8), new TypeRegistry(8));
        module.Register(builder);
        module.Migrate(world, null);
        return module;
    }

    [Fact]
    public void IndependentIdenticalDescendantsFoundDistinctBranches()
    {
        var world = new RuntimeWorld();
        var module = Setup(world);
        var parent = world.CreateEntity(new(1, 1));
        var initial = module.Founder(world, parent, new("test", [new("length", 0, 1, 0, 0, .1)]));
        var changed = initial with { Genes = [initial.Genes[0] with { First = 1, Second = 1 }] };
        var first = module.Inherit(world, changed, null, parent.Position);
        var second = module.Inherit(world, changed, null, parent.Position);
        Assert.True(first.FormsBranch);
        Assert.True(second.FormsBranch);
        var a = module.Birth(world, world.CreateEntity(parent.Position), first);
        var b = module.Birth(world, world.CreateEntity(parent.Position), second);
        Assert.NotEqual(a.Branch, b.Branch);
        Assert.Equal(a.Genes, b.Genes);
    }

    [Fact]
    public void MutationsSurviveSerializationAndHiddenAllelesHaveLessWeight()
    {
        var world = new RuntimeWorld();
        var module = Setup(world, 1);
        var parent = world.CreateEntity(new(1, 1));
        var original = module.Founder(world, parent, new("test", [new("length", 0, 1, .5, .5, .2, DominantFirst: true)]));
        var hidden = original with { Genes = [original.Genes[0] with { Second = 1 }] };
        var expressed = original with { Genes = [original.Genes[0] with { First = 1 }] };
        Assert.InRange(module.Distance(original, hidden), .00001, module.Distance(original, expressed) - .00001);
        var offspring = module.Inherit(world, original, null, parent.Position);
        Assert.NotEmpty(offspring.Mutations);
        var copy = world.Copy();
        Assert.Equal(world.EvolutionHistory.Select(e => e.Number), copy.EvolutionHistory.Select(e => e.Number));
        Assert.Equal(JsonSerializer.Serialize(module.Inherit(world, original, null, parent.Position)),
            JsonSerializer.Serialize(module.Inherit(copy, original, null, parent.Position)));
    }

    [Fact]
    public void InstalledServiceInheritsPlantTraitsAndContinuesAfterCheckpoint()
    {
        using var packages = new GardenTests.GardenPackages(new { heritableDispersal = true, initialPlantCount = 1,
            growthPerSecond = .2, seedIntervalSeconds = .25, maximumPlants = 8 });
        string directory = Path.Combine(packages.Options.PackageRoot, "evolution", "test");
        Directory.CreateDirectory(directory);
        string binary = typeof(RuntimeEvolution).Assembly.Location;
        string name = Path.GetFileName(binary);
        File.Copy(binary, Path.Combine(directory, name));
        WorldCheckpoint.Atomic(Path.Combine(directory, "module.json"),
            new ModuleManifest("evolution", "test", 1, name, typeof(RuntimeEvolution).FullName!)
            {
                SupportsWorldOnly = true, Schemas = new() { [EvolutionData.Component] = 1, [EvolutionData.PendingComponent] = 1 },
                Provides = ["evolution.inherit"],
                Settings = JsonSerializer.SerializeToElement(new { mutationProbability = 1, branchThreshold = .01 }),
                LogicHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(binary)))
            });
        var flora = Directory.GetDirectories(Path.Combine(packages.Options.PackageRoot, "flora"))
            .Select(Path.GetFileName).Single(v => v != "1.0.0")!;
        using var runtime = new RuntimeSession(packages.Options with
        {
            Packages = [.. packages.Options.Packages, new("flora", flora), new("evolution", "test")]
        });
        for (int step = 0; step < 1000 && !runtime.ReadEvolutionEvents(0, runtime.EvolutionEventCount).Any(e => e.Kind == "mutation"); step++)
            runtime.Step();
        Assert.Contains(runtime.ReadEvolutionEvents(0, runtime.EvolutionEventCount), e => e.Kind == "mutation");
        Assert.Contains(runtime.Snapshot().Entities, e => e.Components.ContainsKey(EvolutionData.Component));
        string checkpoint = WorldCheckpoint.Save(Path.Combine(packages.Options.PackageRoot, "checkpoint"), runtime);
        using var restored = WorldCheckpoint.Open(checkpoint);
        for (int step = 0; step < 30; step++) { runtime.Step(); restored.Step(); }
        Assert.Equal(runtime.Snapshot(), restored.Snapshot());
        Assert.Equal(JsonSerializer.Serialize(runtime.ReadEvolutionEvents(0, runtime.EvolutionEventCount)),
            JsonSerializer.Serialize(restored.ReadEvolutionEvents(0, restored.EvolutionEventCount)));
    }

    [Theory]
    [InlineData("individual", 1)]
    [InlineData("group", 2)]
    [InlineData("subspecies", 2)]
    [InlineData("species", 2)]
    [InlineData("next-offspring", 1)]
    [InlineData("founder", 1)]
    public void InterventionTargetsAreHeritableAndAppliedOnce(string mode, int expected)
    {
        var world = new RuntimeWorld();
        var module = new RuntimeEvolution();
        var builder = new ModuleBuilder(new("evolution", "test", 1, "", "")
        {
            Settings = JsonSerializer.SerializeToElement(new { mutationProbability = 0, branchThreshold = .01 })
        }, new TypeRegistry(8), new TypeRegistry(8));
        module.Register(builder);
        module.Migrate(world, null);
        var original = new Genome("test", [new("length", 0, 1, .5, .5, .1)], Parts: [new("base", "base", null, 1, 1)]);
        RuntimeEntity Spawn(RuntimeWorld w, Position p)
        {
            var e = w.CreateEntity(p);
            module.Founder(w, e, original);
            return e;
        }
        var first = Spawn(world, new(1, 1));
        var second = Spawn(world, new(2, 2));
        long branch = EvolutionData.Read(first)!.Branch;
        var command = new EvolutionIntervention("test", mode, "hook", "test", mode == "subspecies" ? branch : null,
            mode == "individual" ? [first.Id] : [first.Id, second.Id], X: 3, Y: 3);
        world.Services = new Dictionary<Type, object>
        {
            [typeof(PartCatalogue)] = new PartCatalogue([new("base", "Base", "body", "#ffffff"), .. builder.PhysicalParts]),
            [typeof(InterventionCatalogue)] = new InterventionCatalogue([command]),
            [typeof(OrganismCatalogue)] = new OrganismCatalogue([new("test", Spawn, (_, _, _) => { })])
        };
        if (mode == "next-offspring")
            module.Birth(world, world.CreateEntity(first.Position), module.Inherit(world, EvolutionData.Read(first)!, null, first.Position));
        foreach (var finalize in builder.Finalizers) finalize(world);
        foreach (var finalize in builder.Finalizers) finalize(world);
        var recipients = world.Entities.Where(e => EvolutionData.Read(e)?.Parts?.Any(p => p.Kind == "hook") == true).ToArray();
        Assert.Equal(expected, recipients.Length);
        Assert.Single(world.EvolutionHistory, e => e.Kind == "intervention");
        var inherited = module.Inherit(world, EvolutionData.Read(recipients[0])!, null, first.Position);
        Assert.Contains(inherited.Genome.Parts!, p => p.Kind == "hook");
    }

    [Fact]
    public void ResourceTransportAndRecyclingPreserveMaterialBalance()
    {
        var world = new RuntimeWorld();
        var module = Setup(world);
        world.Services = new Dictionary<Type, object>
        {
            [typeof(PartCatalogue)] = new PartCatalogue([new("body", "Body", "body", "#ffffff")])
        };
        var entity = world.CreateEntity(new(0, 0));
        module.Founder(world, entity, new("test", [new("growth.recycling", 0, 1, 1, 1, .1),
            new("growth.redistribution", 0, 1, 1, 1, .1)], Parts:
            [new("base", "body", null, .5, .5), new("part-1", "body", "base", .5, .5, .5)]));
        double mass = 1, energy = 1;
        for (int step = 0; step < 20; step++)
        {
            var result = module.Develop(world, entity, mass, energy);
            Assert.Equal(mass, result.BodyMass + result.MaterialLost, 10);
            Assert.InRange(result.EnergySpent, 0, energy);
            var body = entity.Require(EvolutionData.Component).Read<JsonElement>("body").Deserialize<BodyNode[]>()!;
            Assert.Equal(result.BodyMass, body.Sum(n => n.Mass + n.Stock), 10);
            mass = result.BodyMass;
            energy -= result.EnergySpent;
        }
        Assert.True(mass < 1);
    }

    [Fact]
    public void RecombinationCanFoundAnotherBranchWithoutMutation()
    {
        var world = new RuntimeWorld();
        var module = Setup(world, threshold: .12);
        var initial = new Genome("test", [new("length", 0, 1, 0, 0, .1)]);
        var first = world.CreateEntity(new(1, 1));
        var a = module.Founder(world, first, initial);
        var changed = a with { Genes = [a.Genes[0] with { First = 1, Second = 1 }] };
        var b = module.Birth(world, world.CreateEntity(new(1, 1)), module.Inherit(world, changed, null, first.Position));
        var mixed = module.Inherit(world, a, b, first.Position);
        Assert.True(mixed.FormsBranch);
        Assert.Empty(mixed.Mutations);
        Assert.Equal(new[] { a.Branch, b.Branch }, mixed.Parents);
        var offspring = module.Birth(world, world.CreateEntity(new(1, 1)), mixed);
        Assert.NotEqual(a.Branch, offspring.Branch);
        Assert.NotEqual(b.Branch, offspring.Branch);
        Assert.DoesNotContain(world.EvolutionHistory, e => e.Kind == "mutation");
    }

    [Fact]
    public void CrossPackagePhysicalPropertiesEnableAttachmentWithoutSpeciesRules()
    {
        var world = new RuntimeWorld();
        var module = new RuntimeEvolution();
        var builder = new ModuleBuilder(new("evolution", "test", 1, "", ""), new TypeRegistry(8), new TypeRegistry(8));
        module.Register(builder);
        module.Migrate(world, null);
        world.Services = new Dictionary<Type, object>
        {
            [typeof(PartCatalogue)] = new PartCatalogue([.. builder.PhysicalParts, new("cover", "Cover", "body", "#aaaaaa", Fibres: 1)])
        };
        var carrier = world.CreateEntity(new(5, 5));
        var small = world.CreateEntity(new(5.1, 5));
        module.Founder(world, carrier, new("carrier", [], Parts: [new("base", "cover", null, 1, 1)]));
        module.Founder(world, small, new("small", [], Parts: [new("base", "hook", null, 1, 1)]));
        module.Develop(world, carrier, 1, 0);
        module.Develop(world, small, .1, 0);
        foreach (var finalize in builder.Finalizers) finalize(world);
        carrier.Position = new(7, 7);
        foreach (var finalize in builder.Finalizers) finalize(world);
        Assert.Equal(carrier.Position, small.Position);
    }

    [Fact]
    public void RecessivePartCanBeHiddenAndThenExpressedByTwoCopies()
    {
        var world = new RuntimeWorld();
        var module = Setup(world);
        var body = new InheritedPart("base", "body", null, 1, 1);
        var hidden = new InheritedPart("extra", "body", "base", .2, 0, Recessive: true);
        var original = new Genome("test", [], Parts: [body]);
        var carrier = original with { Parts = [body, hidden] };
        var expressed = original with { Parts = [body, hidden with { Second = .2 }] };
        Assert.Equal(0, hidden.Size);
        Assert.True(module.Distance(original, carrier) < module.Distance(original, expressed));
        Assert.Equal(.2, expressed.Parts![1].Size, 12);
    }
}
