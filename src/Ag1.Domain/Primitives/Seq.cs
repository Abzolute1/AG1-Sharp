using System.Globalization;

namespace Ag1.Domain.Primitives;

/// <summary>
/// The global, gap-free position of an event in the journal. The first event has sequence 1; 0 means "before the first event".
/// </summary>
public readonly record struct Seq : IComparable<Seq>
{
    /// <summary>Creates a sequence number.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public Seq(long value)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(value);
        Value = value;
    }

    /// <summary>The position before the first event.</summary>
    public static Seq None => default;

    /// <summary>The sequence number.</summary>
    public long Value { get; }

    /// <summary>The position that follows this one.</summary>
    public Seq Next() => new(checked(Value + 1));

    /// <inheritdoc />
    public int CompareTo(Seq other) => Value.CompareTo(other.Value);

    /// <inheritdoc />
    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);

    public static bool operator <(Seq left, Seq right) => left.Value < right.Value;

    public static bool operator >(Seq left, Seq right) => left.Value > right.Value;

    public static bool operator <=(Seq left, Seq right) => left.Value <= right.Value;

    public static bool operator >=(Seq left, Seq right) => left.Value >= right.Value;
}
