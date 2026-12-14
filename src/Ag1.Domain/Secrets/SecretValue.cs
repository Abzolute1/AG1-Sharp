using System.Diagnostics;

namespace Ag1.Domain.Secrets;

/// <summary>
/// A secret's characters (plan revision 61, C2). Nothing returns them: <see cref="ToString"/> and the debugger show
/// <c>[secret]</c>, and the value is read only inside <see cref="Use{T}"/>, as a span that must not outlive the call.
/// <see cref="Dispose"/> clears it, and a cleared secret refuses to be read.
/// </summary>
[Secret]
[DebuggerDisplay("[secret]")]
public sealed class SecretValue : IDisposable
{
    /// <summary>The text a secret shows of itself.</summary>
    public const string Shown = "[secret]";

    private readonly char[] _value;
    private bool _cleared;

    /// <summary>Takes a copy of <paramref name="value"/>.</summary>
    public SecretValue(ReadOnlySpan<char> value) => _value = value.ToArray();

    /// <summary>How many characters the secret has; it says nothing of which.</summary>
    public int Length => _value.Length;

    /// <summary>Reads the value inside <paramref name="read"/>, which must not keep the span.</summary>
    /// <exception cref="ObjectDisposedException">The secret was cleared.</exception>
    public T Use<T>(ReadFunc<T> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        ObjectDisposedException.ThrowIf(_cleared, this);
        return read(_value);
    }

    /// <inheritdoc />
    public override string ToString() => Shown;

    /// <summary>Clears the value.</summary>
    public void Dispose()
    {
        Array.Clear(_value);
        _cleared = true;
    }

    /// <summary>What reads a secret's characters.</summary>
    public delegate T ReadFunc<out T>(ReadOnlySpan<char> value);
}
