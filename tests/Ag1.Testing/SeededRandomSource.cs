using System.Buffers.Binary;
using Ag1.Domain.Ports;

namespace Ag1.Testing;

/// <summary>
/// Deterministic randomness for tests: SplitMix64 from a fixed seed. The same seed always yields the same bytes.
/// </summary>
public sealed class SeededRandomSource : IRandomSource
{
    private readonly Lock _gate = new();
    private ulong _state;

    /// <summary>Creates a generator from <paramref name="seed"/>.</summary>
    public SeededRandomSource(ulong seed) => _state = seed;

    /// <inheritdoc />
    public void Fill(Span<byte> destination)
    {
        Span<byte> word = stackalloc byte[8];
        lock (_gate)
        {
            while (!destination.IsEmpty)
            {
                BinaryPrimitives.WriteUInt64LittleEndian(word, NextWord());
                int count = Math.Min(word.Length, destination.Length);
                word[..count].CopyTo(destination);
                destination = destination[count..];
            }
        }
    }

    /// <summary>Returns a value in <c>[0, exclusiveMax)</c>.</summary>
    public int NextInt(int exclusiveMax)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(exclusiveMax);
        lock (_gate)
        {
            return (int)(NextWord() % (ulong)exclusiveMax);
        }
    }

    /// <summary>Returns a value in <c>[min, exclusiveMax)</c>.</summary>
    public int NextInt(int min, int exclusiveMax) => min + NextInt(exclusiveMax - min);

    /// <summary>Returns true with probability <paramref name="numerator"/>/<paramref name="denominator"/>.</summary>
    public bool Chance(int numerator, int denominator) => NextInt(denominator) < numerator;

    /// <summary>Picks one element.</summary>
    public T Pick<T>(IReadOnlyList<T> items) => items[NextInt(items.Count)];

    /// <summary>Shuffles <paramref name="items"/> in place (Fisher-Yates).</summary>
    public void Shuffle<T>(IList<T> items)
    {
        for (int i = items.Count - 1; i > 0; i--)
        {
            int j = NextInt(i + 1);
            (items[i], items[j]) = (items[j], items[i]);
        }
    }

    private ulong NextWord()
    {
        _state += 0x9E3779B97F4A7C15UL;
        ulong z = _state;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }
}
