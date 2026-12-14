using System.Text.Json;
using Ag1.Testing;
using Ag1.Testing.Ipc;

namespace Ag1.Fuzz;

/// <summary>
/// The committed seed corpus of each fuzz target (P5.4 contract 12, P5.5; plan revision 67,
/// design notes C3): <c>fixtures/fuzz/&lt;target&gt;/&lt;name&gt;.hex</c>, built
/// deterministically from the target's committed fixtures and seeded mutations of them, and written as hexadecimal text
/// like the frame corpus. Set <c>AG1S_UPDATE_FIXTURES=1</c> to write the files from <see cref="Build"/>; after a
/// fixture a target takes from changes, they are written again in the same commit.
/// </summary>
public static class SeedCorpus
{
    /// <summary>AC-5.11 and P5.5: at least 400 seeds per target.</summary>
    public const int MinSeedsPerTarget = 400;

    /// <summary>How many seeds each target's corpus is built with.</summary>
    public const int SeedsPerTarget = 420;

    /// <summary>The largest seed. The oversized-event fixtures are larger, and are tested in <c>Ag1.Providers.Tests</c>.</summary>
    public const int MaxSeedBytes = 64 * 1024;

    private const ulong Seed = 42;

    private static readonly byte[] Interesting = [0x00, (byte)'\n', (byte)'\r', (byte)':', (byte)' ', (byte)'{', (byte)'}', (byte)'[', (byte)'"', (byte)'\\', 0x7F, 0xC3, 0xFF];

    /// <summary>The directory of a target's corpus.</summary>
    public static string DirectoryOf(string target) => RepositoryPaths.Fixture("fuzz", target);

    /// <summary>The seeds of <paramref name="target"/>: each source as it is, then seeded mutations until there are <see cref="SeedsPerTarget"/>.</summary>
    public static IReadOnlyList<FuzzSeed> Build(string target)
    {
        IReadOnlyList<FuzzSeed> sources = Sources(target);
        var seeds = new List<FuzzSeed>(SeedsPerTarget);
        seeds.AddRange(sources.Take(SeedsPerTarget));
        var random = new SeededRandomSource(Seed + (ulong)Targets.All.ToList().FindIndex(one => string.Equals(one.Name, target, StringComparison.Ordinal)));
        for (int number = 1; seeds.Count < SeedsPerTarget; number++)
        {
            FuzzSeed from = random.Pick(sources);
            (string operation, byte[] bytes) = Mutate(random, from.Bytes.ToArray(), random.Pick(sources).Bytes.ToArray());
            if (bytes.Length <= MaxSeedBytes)
            {
                seeds.Add(new FuzzSeed($"mutant-{number:D3}-{operation}-{from.Name}", bytes));
            }
        }

        return seeds;
    }

    /// <summary>Writes the files of a target's corpus, after removing those it no longer has.</summary>
    public static void WriteTo(string target)
    {
        string directory = DirectoryOf(target);
        Directory.CreateDirectory(directory);
        foreach (string stale in Directory.GetFiles(directory, "*.hex"))
        {
            File.Delete(stale);
        }

        foreach (FuzzSeed seed in Build(target))
        {
            File.WriteAllText(Path.Combine(directory, seed.FileName), FrameCorpus.ToHexText(seed.Bytes.Span));
        }
    }

    /// <summary>The names of the seed files on disk, in ordinal order.</summary>
    public static string[] FilesOnDisk(string target) =>
        Directory.Exists(DirectoryOf(target))
            ? [.. Directory.GetFiles(DirectoryOf(target), "*.hex").Select(static path => Path.GetFileName(path)).Order(StringComparer.Ordinal)]
            : [];

    /// <summary>The bytes of one seed file.</summary>
    public static byte[] Read(string target, string file) => FrameCorpus.FromHexText(File.ReadAllText(Path.Combine(DirectoryOf(target), file)));

    /// <summary>The committed fixtures a target's corpus is built from, each at most <see cref="MaxSeedBytes"/>.</summary>
    private static IReadOnlyList<FuzzSeed> Sources(string target)
    {
        IEnumerable<FuzzSeed> sources = target switch
        {
            "sse" => Sse("anthropic").Concat(Sse("openai")),
            "anthropic" => Sse("anthropic"),
            "openai" => Sse("openai"),
            "frames" => Directory.GetFiles(RepositoryPaths.Fixture("ipc", "frames"), "*.hex")
                .Select(static path => new FuzzSeed("frame-" + Path.GetFileNameWithoutExtension(path), FrameCorpus.FromHexText(File.ReadAllText(path)))),
            "canonical-json" => Vectors(),
            "mcp-wire" => WireAndPathSeeds.McpLines(),
            "paths" => WireAndPathSeeds.Paths(),
            _ => throw new ArgumentException($"No fuzz target is called '{target}'.", nameof(target)),
        };
        return [.. sources.Where(static seed => seed.Bytes.Length <= MaxSeedBytes).OrderBy(static seed => seed.Name, StringComparer.Ordinal)];
    }

    private static IEnumerable<FuzzSeed> Sse(string protocol) =>
        Directory.GetFiles(RepositoryPaths.Fixture("providers", protocol), "*.sse")
            .Select(path => new FuzzSeed($"{protocol}-{Path.GetFileNameWithoutExtension(path)}", File.ReadAllBytes(path)));

    private static IEnumerable<FuzzSeed> Vectors()
    {
        using JsonDocument vectors = JsonDocument.Parse(File.ReadAllBytes(RepositoryPaths.Fixture("canonical-json", "vectors.json")));
        return [.. vectors.RootElement.GetProperty("vectors").EnumerateArray()
            .Select(static vector => new FuzzSeed("vector-" + vector.GetProperty("name").GetString(), Convert.FromBase64String(vector.GetProperty("input").GetString()!)))];
    }

    /// <summary>One mutation of <paramref name="bytes"/>, named; <paramref name="other"/> is what a splice takes its end from.</summary>
    private static (string Operation, byte[] Bytes) Mutate(SeededRandomSource random, byte[] bytes, byte[] other)
    {
        if (bytes.Length == 0)
        {
            return ("insert", [random.Pick(Interesting)]);
        }

        int at = random.NextInt(bytes.Length);
        switch (random.NextInt(6))
        {
            case 0:
                byte[] flipped = [.. bytes];
                flipped[at] ^= (byte)(1 << random.NextInt(8));
                return ("flip", flipped);
            case 1:
                return ("insert", [.. bytes.AsSpan(0, at), random.Chance(1, 2) ? random.Pick(Interesting) : (byte)random.NextInt(256), .. bytes.AsSpan(at)]);
            case 2:
                int deleted = Math.Min(random.NextInt(1, 9), bytes.Length - at);
                return ("delete", [.. bytes.AsSpan(0, at), .. bytes.AsSpan(at + deleted)]);
            case 3:
                int doubled = Math.Min(random.NextInt(1, 65), bytes.Length - at);
                return ("double", [.. bytes.AsSpan(0, at + doubled), .. bytes.AsSpan(at)]);
            case 4:
                return ("cut", bytes[..at]);
            default:
                return ("splice", [.. bytes.AsSpan(0, at), .. other.AsSpan(other.Length == 0 ? 0 : random.NextInt(other.Length))]);
        }
    }
}
