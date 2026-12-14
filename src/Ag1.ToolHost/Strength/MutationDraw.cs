using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Ag1.ToolHost.Strength;

/// <summary>
/// Which changes a strength check makes (2026-12-10): at most <see cref="Most"/>, spread over the files, drawn by a generator seeded from a
/// digest of the project's files, so that the same sources and tests always draw the same changes and any edit of them draws others. The
/// files are put in an order drawn from the seed, each file's sites likewise, and the changes are taken from the files in turn, one from
/// each, until there are enough or none is left; they are made in order of file and position.
/// </summary>
internal static class MutationDraw
{
    /// <summary>The most changes one check makes.</summary>
    public const int Most = 40;

    /// <summary>
    /// The changes drawn from <paramref name="sites"/>, grouped by file, with <paramref name="seed"/>: every site when there are at most
    /// <paramref name="most"/>.
    /// </summary>
    public static IReadOnlyList<Mutation> Draw(IReadOnlyList<IReadOnlyList<Mutation>> sites, ReadOnlySpan<byte> seed, int most = Most)
    {
        var random = new SeededRandom(seed);
        List<Queue<Mutation>> files = [.. Shuffled(sites.Where(static file => file.Count > 0).OrderBy(static file => file[0].Path, StringComparer.Ordinal).ToList(), random)
            .Select(file => new Queue<Mutation>(Shuffled([.. file], random)))];
        var drawn = new List<Mutation>();
        while (drawn.Count < most && files.Count > 0)
        {
            for (int i = 0; i < files.Count && drawn.Count < most; i++)
            {
                drawn.Add(files[i].Dequeue());
            }

            files.RemoveAll(static file => file.Count == 0);
        }

        return [.. drawn.OrderBy(static mutation => mutation.Path, StringComparer.Ordinal).ThenBy(static mutation => mutation.Start)];
    }

    private static List<T> Shuffled<T>(List<T> items, SeededRandom random)
    {
        for (int i = items.Count - 1; i > 0; i--)
        {
            int j = random.Below(i + 1);
            (items[i], items[j]) = (items[j], items[i]);
        }

        return items;
    }

    /// <summary>A generator that gives the same numbers for the same seed on any machine: SHA-256 of the seed and a counter.</summary>
    private sealed class SeededRandom
    {
        private readonly byte[] _seed;
        private ulong _counter;

        public SeededRandom(ReadOnlySpan<byte> seed) => _seed = seed.ToArray();

        /// <summary>A number from 0 to <paramref name="bound"/> less one.</summary>
        public int Below(int bound)
        {
            Span<byte> input = stackalloc byte[_seed.Length + sizeof(ulong)];
            _seed.CopyTo(input);
            BinaryPrimitives.WriteUInt64LittleEndian(input[_seed.Length..], _counter++);
            Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
            SHA256.HashData(input, hash);
            return (int)(BinaryPrimitives.ReadUInt64LittleEndian(hash) % (ulong)bound);
        }
    }
}
