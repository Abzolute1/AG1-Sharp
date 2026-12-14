using Ag1.Domain.Ports;
using Ag1.Domain.Secrets;

namespace Ag1.Testing.Secrets;

/// <summary>
/// The deterministic stand-in for the vault (design spec §5.4; plan revision 61, C2): values set by the test, each told to
/// the redactor when it is stored, so that a redactor never misses a value the vault could hand out. A value shorter
/// than <see cref="Redactor.MinTold"/> is refused, as the redactor would not take it.
/// </summary>
public sealed class InMemoryVault : ISecretVault
{
    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);
    private readonly Redactor _redactor;

    public InMemoryVault(Redactor redactor) => _redactor = redactor;

    /// <summary>How many values were asked for, found or not.</summary>
    public int Asked { get; private set; }

    /// <summary>Stores <paramref name="value"/> under <paramref name="secretRef"/> and tells the redactor of it.</summary>
    /// <exception cref="ArgumentException">The value is shorter than <see cref="Redactor.MinTold"/>.</exception>
    public void Set(string secretRef, string value)
    {
        using var secret = new SecretValue(value);
        if (!_redactor.Tell(secret))
        {
            throw new ArgumentException($"A secret is at least {Redactor.MinTold} characters.", nameof(value));
        }

        _values[secretRef] = value;
    }

    /// <inheritdoc />
    public ValueTask<SecretValue?> TryGetAsync(string secretRef, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Asked++;
        return _values.TryGetValue(secretRef, out string? value) ? HandedAsync(value) : ValueTask.FromResult<SecretValue?>(null);
    }

    /// <summary>A value the caller owns and disposes.</summary>
    private static async ValueTask<SecretValue?> HandedAsync(string value)
    {
        await Task.CompletedTask.ConfigureAwait(false);
        return new SecretValue(value);
    }
}
