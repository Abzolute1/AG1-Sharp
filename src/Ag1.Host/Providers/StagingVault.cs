using System.Globalization;
using Ag1.Domain.Ports;
using Ag1.Domain.Secrets;

namespace Ag1.Host.Providers;

/// <summary>
/// The provider egress's vault (provider setup of 2026-12-03): the Host's vault, and for the length of one key check, a key the owner
/// has just typed and the Host has not stored yet, under a one-time reference no profile, model or file can name. The staged key lives
/// in this process's memory only, is told to the redactor before anything is sent, and is cleared when the check ends; nothing here
/// writes it anywhere.
/// </summary>
internal sealed class StagingVault(ISecretVault vault) : ISecretVault
{
    /// <summary>The start of every staged reference: a '#' no vault name has, so that none can be named from outside.</summary>
    public const string Mark = "#staged-";

    private readonly Lock _gate = new();
    private readonly Dictionary<string, SecretValue> _staged = new(StringComparer.Ordinal);
    private long _next;

    /// <summary>Stages <paramref name="value"/>; disposing the answer unstages it. The caller keeps and clears the value.</summary>
    public Staged Stage(SecretValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Redactor.Shared.Tell(value);
        lock (_gate)
        {
            string reference = Mark + (++_next).ToString(CultureInfo.InvariantCulture);
            _staged[reference] = value;
            return new Staged(this, reference);
        }
    }

    /// <inheritdoc />
    public ValueTask<SecretValue?> TryGetAsync(string secretRef, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(secretRef);
        if (!secretRef.StartsWith(Mark, StringComparison.Ordinal))
        {
            return vault.TryGetAsync(secretRef, cancellationToken);
        }

        lock (_gate)
        {
            // A copy: the egress disposes what it is handed, and the staged value stays the caller's.
            return ValueTask.FromResult(_staged.TryGetValue(secretRef, out SecretValue? staged) ? staged.Use(static span => new SecretValue(span)) : null);
        }
    }

    private void Unstage(string reference)
    {
        lock (_gate)
        {
            _staged.Remove(reference);
        }
    }

    /// <summary>A staged key's reference, unstaged when disposed.</summary>
    internal sealed class Staged : IDisposable
    {
        private readonly StagingVault _vault;

        internal Staged(StagingVault vault, string reference)
        {
            _vault = vault;
            Reference = reference;
        }

        /// <summary>The one-time reference a request names it by.</summary>
        public string Reference { get; }

        /// <inheritdoc />
        public void Dispose() => _vault.Unstage(Reference);
    }
}
