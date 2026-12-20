using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Text.Json;
using ArtificialLife.Core;

namespace ArtificialLife.Application;

public sealed record WorldSave(int FormatVersion, RuntimeOptions Options, RuntimeWorld World, long Revision,
    double LastReward, string[] ObservationKeys, string[] ActionKeys, ModuleManifest[] Modules,
    EvolutionArchiveSegment[]? EvolutionArchive = null);

public sealed record EvolutionArchiveSegment(long First, int Count, string Sha256);

/// <summary>Complete physical state; controller optimizer/replay are deliberately not part of this format.</summary>
public static class WorldCheckpoint
{
    public static string Save(string directory, RuntimeSession session, ArchiveCache? cache = null, Action? progress = null)
    {
        var world = session.CaptureWorld();
        Directory.CreateDirectory(directory);
        string generation = "world-" + Guid.NewGuid().ToString("N");
        string path = Path.Combine(directory, generation);
        Directory.CreateDirectory(path);
        foreach (var package in session.PresentationPackages)
        {
            new RuntimePackageImporter(Path.Combine(path, "packages")).Import([package.Directory]);
            var manifest = new PackageCatalog(Path.Combine(path, "packages")).Read(new(package.Manifest.Id, package.Manifest.Version));
            if (!RuntimeSession.SameLogic(package.Manifest, manifest with { Settings = package.Manifest.Settings })) throw new InvalidDataException("Package changed during checkpoint.");
            progress?.Invoke();
        }
        var options = session.Options with { PackageRoot = "packages", Packages = session.Packages.Select(p => new PackageReference(p.Id, p.Version)).ToArray(), Settings = session.Packages.ToDictionary(p => p.Id, p => p.Settings.Clone()) };
        var archive = WriteEvolutionArchive(path, world.EvolutionHistory, cache, progress);
        var save = new WorldSave(1, options, world, session.Revision, session.LastReward, session.ObservationKeys.ToArray(), session.ActionKeys.ToArray(), session.Packages.ToArray(), archive);
        string file = Path.Combine(path, "world.json");
        Atomic(file, save);
        progress?.Invoke();
        string checksum = Hash(file);
        Atomic(Path.Combine(path, "checksum.json"), checksum);
        Atomic(Path.Combine(directory, "current"), new Pointer(generation, checksum));
        cache?.Remember(path, world.EvolutionHistory, archive);
        return path;
    }
    public static string Resolve(string directory)
    {
        if (!File.Exists(Path.Combine(directory, "current"))) return Path.GetFullPath(directory);
        var pointer = JsonSerializer.Deserialize<Pointer>(File.ReadAllText(Path.Combine(directory, "current")), PackageCatalog.Json) ?? throw new InvalidDataException("Missing world pointer.");
        string path = PackageCatalog.FileWithin(directory, pointer.Generation);
        if (Hash(Path.Combine(path, "world.json")) != pointer.Sha256) throw new InvalidDataException("World checkpoint checksum mismatch.");
        return path;
    }
    public static WorldSave Read(string directory)
    {
        string path = Resolve(directory);
        if (JsonSerializer.Deserialize<string>(File.ReadAllText(Path.Combine(path, "checksum.json"))) != Hash(Path.Combine(path, "world.json"))) throw new InvalidDataException("World checksum mismatch.");
        var save = JsonSerializer.Deserialize<WorldSave>(File.ReadAllText(Path.Combine(path, "world.json")), PackageCatalog.Json) ?? throw new InvalidDataException("Empty world checkpoint.");
        if (save.FormatVersion != 1 || save.Revision < 0 || !double.IsFinite(save.LastReward)) throw new InvalidDataException("Invalid world checkpoint.");
        var options = save.Options with { PackageRoot = Path.Combine(path, "packages") };
        if (!options.Packages.SequenceEqual(save.Modules.Select(m => new PackageReference(m.Id, m.Version)))) throw new InvalidDataException("World package mismatch.");
        var catalog = new PackageCatalog(options.PackageRoot);
        foreach (var expected in save.Modules)
        {
            var actual = catalog.Read(new(expected.Id, expected.Version));
            if (JsonSerializer.Serialize(expected) != JsonSerializer.Serialize(actual with { Settings = expected.Settings }) || !options.Settings.TryGetValue(expected.Id, out var settings) || settings.GetRawText() != expected.Settings.GetRawText()) throw new InvalidDataException("World module mismatch.");
        }
        if ((options.Mode == RuntimeMode.WorldOnly) == save.World.HasAgent || JsonSerializer.Serialize(options.World) != JsonSerializer.Serialize(save.World.Options)) throw new InvalidDataException("World options mismatch.");
        long sequence = 1;
        foreach (var segment in save.EvolutionArchive ?? [])
        {
            string archivePath = Path.Combine(path, "evolution", segment.First + ".json");
            if (segment.First != sequence || Hash(archivePath) != segment.Sha256)
                throw new InvalidDataException("Evolution archive checksum or sequence mismatch.");
            var events = JsonSerializer.Deserialize<EvolutionEvent[]>(File.ReadAllText(archivePath), PackageCatalog.Json)
                ?? throw new InvalidDataException("Empty evolution archive segment.");
            if (events.Length != segment.Count || events.Any(e => e.Number != sequence++))
                throw new InvalidDataException("Evolution archive event sequence mismatch.");
            save.World.EvolutionHistory.AddRange(events);
        }
        return save with { Options = options };
    }

    private const int ArchivePageSize = 4096;
    private static EvolutionArchiveSegment[] WriteEvolutionArchive(string path, List<EvolutionEvent> history, ArchiveCache? cache, Action? progress)
    {
        var result = new List<EvolutionArchiveSegment>();
        foreach (var events in history.Chunk(ArchivePageSize))
        {
            string file = Path.Combine(path, "evolution", events[0].Number + ".json");
            var reused = cache?.TryReuse(file, events);
            if (reused is not null) result.Add(reused);
            else
            {
                Atomic(file, events);
                result.Add(new(events[0].Number, events.Length, Hash(file)));
            }
            progress?.Invoke();
        }
        return [.. result];
    }
    public static RuntimeSession Open(string directory, IAgentController? controller = null)
    {
        var save = Read(directory);
        if (save.Options.Mode != RuntimeMode.WorldOnly && controller is null) throw new InvalidOperationException("Provide an explicit controller to restore an inhabited world; optimizer/replay are not restored.");
        var runtime = RuntimeSessionFactory.Create(save.Options, controller, observationKeys: save.ObservationKeys, actionKeys: save.ActionKeys, restoredWorld: save.World, restoredModules: save.Modules);
        try { runtime.RestoreState(save.World, save.Revision, save.ObservationKeys, save.ActionKeys, save.LastReward); return runtime; }
        catch { runtime.Dispose(); throw; }
    }
    // The owner retains this cache across saves of a continuous world. Complete pages
    // are immutable; every checkpoint contains its own links or copies and hashes.
    public sealed class ArchiveCache
    {
        private string? generation;
        private IReadOnlyList<EvolutionEvent> prefix = [];
        private Dictionary<long, EvolutionArchiveSegment> pages = new();

        public ArchiveCache() { }
        public ArchiveCache(string generation, WorldSave validated) =>
            Remember(generation, validated.World.EvolutionHistory, validated.EvolutionArchive ?? []);

        internal void Remember(string path, IReadOnlyList<EvolutionEvent> history, EvolutionArchiveSegment[] segments)
        {
            generation = path;
            prefix = history;
            pages = segments.Where(s => s.Count == ArchivePageSize).ToDictionary(s => s.First);
        }

        internal EvolutionArchiveSegment? TryReuse(string destination, EvolutionEvent[] events)
        {
            if (generation is null || events.Length != ArchivePageSize ||
                !pages.TryGetValue(events[0].Number, out var segment)) return null;
            int offset = checked((int)segment.First - 1);
            if (offset + events.Length > prefix.Count) return null;
            for (int i = 0; i < events.Length; i++)
                if (!ReferenceEquals(events[i], prefix[offset + i])) return null;
            string source = Path.Combine(generation, "evolution", segment.First + ".json");
            if (!File.Exists(source)) return null;
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            if (!TryLink(source, destination))
            {
                File.Copy(source, destination);
                using var stream = new FileStream(destination, FileMode.Open, FileAccess.Write);
                stream.Flush(true);
            }
            return segment;
        }

        private static bool TryLink(string source, string destination) => OperatingSystem.IsWindows()
            ? CreateHardLink(destination, source, IntPtr.Zero)
            : OperatingSystem.IsLinux() && Link(source, destination) == 0;

        [DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CreateHardLink(string destination, string source, IntPtr security);

        [DllImport("libc", EntryPoint = "link", SetLastError = true)]
        private static extern int Link(string source, string destination);
    }

    internal static string Hash(string file)
    {
        using var stream = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
    public static void Atomic<T>(string path, T value, bool durable = true)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { JsonSerializer.Serialize(stream, value, PackageCatalog.Json); stream.Flush(durable); }
        try
        {
            for (int attempt = 0; ; attempt++)
            {
                try { File.Move(temporary, path, true); break; }
                // Windows readers without FileShare.Delete can briefly prevent replacement.
                catch (Exception ex) when (OperatingSystem.IsWindows() && attempt < 8 &&
                    ex is IOException or UnauthorizedAccessException && (ex.HResult & 0xffff) is 5 or 32 or 33)
                {
                    Thread.Sleep(1 << attempt);
                }
            }
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
    private sealed record Pointer(string Generation, string Sha256);
}
