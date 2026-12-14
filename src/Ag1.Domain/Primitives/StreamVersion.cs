using System.Globalization;

namespace Ag1.Domain.Primitives;

/// <summary>
/// The number of events in one stream, which is also the <c>stream_seq</c> of its last event. An append states the
/// version it expects; a mismatch is a concurrency conflict (design spec §7.3.2).
/// </summary>
public readonly record struct StreamVersion : IComparable<StreamVersion>
{
    /// <summary>Creates a stream version.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public StreamVersion(long value)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(value);
        Value = value;
    }

    /// <summary>The version of a stream that has no events.</summary>
    public static StreamVersion Empty => default;

    /// <summary>The number of events in the stream.</summary>
    public long Value { get; }

    /// <summary>The version after appending <paramref name="count"/> events.</summary>
    public StreamVersion Advance(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        return new StreamVersion(checked(Value + count));
    }

    /// <inheritdoc />
    public int CompareTo(StreamVersion other) => Value.CompareTo(other.Value);

    /// <inheritdoc />
    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);

    public static bool operator <(StreamVersion left, StreamVersion right) => left.Value < right.Value;

    public static bool operator >(StreamVersion left, StreamVersion right) => left.Value > right.Value;

    public static bool operator <=(StreamVersion left, StreamVersion right) => left.Value <= right.Value;

    public static bool operator >=(StreamVersion left, StreamVersion right) => left.Value >= right.Value;
}
