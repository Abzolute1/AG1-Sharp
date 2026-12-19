using Ag1.Domain.Ports;
using Ag1.Domain.Secrets;

namespace Ag1.Host.Tests.Mcp.Catalog.Support;

/// <summary>A vault in memory that both stores and gives (2026-12-03), every value it was given kept for the test to read.</summary>
internal sealed class MemorySecrets : ISecretStore, ISecretVault
{
    public Action? AfterWrite { get; set; }
    public bool LoseAcknowledgement { get; set; }
    public string? LoseNextWriteFor { get; set; }
    public string? RefuseDelete { get; set; }

    private readonly Lock _gate = new();
    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

    /// <summary>The values held, by <c>kind/name</c>.</summary>
    public IReadOnlyDictionary<string, string> Values
    {
        get
        {
            lock (_gate)
            {
                return new Dictionary<string, string>(_values, StringComparer.Ordinal);
            }
        }
    }

    public ValueTask<SecretStatus> SetAsync(string kind, string name, SecretValue value, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(value);
        string text = value.Use(static span => new string(span));
        lock (_gate)
        {
            _values[kind + "/" + name] = text;
        }

        AfterWrite?.Invoke();
        if (LoseAcknowledgement || string.Equals(name, LoseNextWriteFor, StringComparison.Ordinal))
        {
            LoseNextWriteFor = null;
            throw new IOException("Lost acknowledgement");
        }

        return ValueTask.FromResult(new SecretStatus(true, "fp" + text.Length));
    }

    public ValueTask<string> FingerprintAsync(string kind, string name, SecretValue value, CancellationToken cancellationToken) => ValueTask.FromResult("fp");

    public ValueTask<SecretStatus> StatusAsync(string kind, string name, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return ValueTask.FromResult(_values.ContainsKey(kind + "/" + name) ? new SecretStatus(true, "fp") : SecretStatus.Absent);
        }
    }

    public ValueTask<bool> DeleteAsync(string kind, string name, CancellationToken cancellationToken)
    {
        bool removed;
        lock (_gate)
        {
            if (string.Equals(name, RefuseDelete, StringComparison.Ordinal))
            {
                throw new IOException("Vault unavailable");
            }

            removed = _values.Remove(kind + "/" + name);
        }

        AfterWrite?.Invoke();
        return ValueTask.FromResult(removed);
    }

    /// <summary>A value the caller owns and disposes.</summary>
    private static async ValueTask<SecretValue?> HandedAsync(string value)
    {
        await Task.CompletedTask.ConfigureAwait(false);
        return new SecretValue(value);
    }

    public ValueTask<SecretValue?> TryGetAsync(string reference, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return _values.TryGetValue(SecretNames.ProviderKind + "/" + reference, out string? value) ? HandedAsync(value) : ValueTask.FromResult<SecretValue?>(null);
        }
    }
}
