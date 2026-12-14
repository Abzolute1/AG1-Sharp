using Ag1.Domain.Ports;
using Ag1.Domain.Secrets;
using Ag1.Host.Providers;
using Ag1.Host.Providers.Catalog;
using Ag1.Testing.Providers;

namespace Ag1.Host.Tests.Providers.Keys;

/// <summary>
/// A read of the vault that began before a key changed never replaces what a read begun after it found (seen 2026-12-10 in a whole
/// run: a key stored and checked "ok" was answered as not connected). The Host reads the vault in the background as it starts and
/// before each turn; a key the owner sets meanwhile is read again at once, and that read is the one the directory keeps.
/// </summary>
public sealed class KeyReadOrderTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_read_begun_before_a_key_was_set_and_ended_after_does_not_hide_the_key()
    {
        var vault = new HeldVault();
        await using var directory = new ProviderDirectory(ShippedCatalog.Shipped, new ProviderStateStore(Path.Combine(Path.GetTempPath(), "ag1s-keyorder-never-written")), vault, new ScriptedEgress((_, _) => throw new InvalidOperationException("nothing is sent")), TimeProvider.System, detector: null, [], readLists: false);

        // The background read of the start: it finds no key and is held before it records what it found.
        Task early = directory.RefreshAsync([], force: true, Ct);
        await vault.Held.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);

        // The owner's key is stored, and read again as a key set is.
        vault.Present = true;
        directory.KeysChanged();
        await directory.RefreshAsync([], force: false, Ct);
        bool afterSet = directory.HasKey("anthropic");

        vault.Release.SetResult();
        await early.WaitAsync(TimeSpan.FromSeconds(30), Ct);
        await directory.RefreshAsync([], force: false, Ct);

        Assert.Equal((true, true), (afterSet, directory.HasKey("anthropic")));
    }

    /// <summary>A vault whose first read of <c>anthropic</c> answers what was stored when it was asked, once it is released.</summary>
    private sealed class HeldVault : ISecretStore
    {
        private int _reads;
        private volatile bool _present;

        public bool Present
        {
            get => _present;
            set => _present = value;
        }

        public TaskCompletionSource Held { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async ValueTask<SecretStatus> StatusAsync(string kind, string name, CancellationToken cancellationToken)
        {
            SecretStatus now = Present ? new SecretStatus(true, "0123abcd") : SecretStatus.Absent;
            if (string.Equals(name, "anthropic", StringComparison.Ordinal) && Interlocked.Increment(ref _reads) == 1)
            {
                Held.SetResult();
                await Release.Task.WaitAsync(cancellationToken);
            }

            return now;
        }

        public ValueTask<SecretStatus> SetAsync(string kind, string name, SecretValue value, CancellationToken cancellationToken) => throw new InvalidOperationException("nothing is stored");

        public ValueTask<string> FingerprintAsync(string kind, string name, SecretValue value, CancellationToken cancellationToken) => ValueTask.FromResult("00000000");

        public ValueTask<bool> DeleteAsync(string kind, string name, CancellationToken cancellationToken) => ValueTask.FromResult(false);
    }
}
