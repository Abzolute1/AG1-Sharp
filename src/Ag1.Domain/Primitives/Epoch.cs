using System.Globalization;

namespace Ag1.Domain.Primitives;

/// <summary>
/// A writer lifetime. Every open of the journal for writing advances the epoch by one, which fences every
/// writer, ticket and approval of an earlier epoch (design spec §7.4). Epoch 0 means "no writer has ever opened".
/// </summary>
public readonly record struct Epoch : IComparable<Epoch>
{
    /// <summary>Creates an epoch.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public Epoch(int value)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(value);
        Value = value;
    }

    /// <summary>The epoch number.</summary>
    public int Value { get; }

    /// <summary>The epoch that follows this one.</summary>
    public Epoch Next() => new(checked(Value + 1));

    /// <inheritdoc />
    public int CompareTo(Epoch other) => Value.CompareTo(other.Value);

    /// <inheritdoc />
    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);

    public static bool operator <(Epoch left, Epoch right) => left.Value < right.Value;

    public static bool operator >(Epoch left, Epoch right) => left.Value > right.Value;

    public static bool operator <=(Epoch left, Epoch right) => left.Value <= right.Value;

    public static bool operator >=(Epoch left, Epoch right) => left.Value >= right.Value;
}
