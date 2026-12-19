using System.Security.Cryptography;
using System.Text;
using Ag1.Domain.Errors;
using Ag1.Domain.Secrets;
using Ag1.Security.Windows.Secrets;
using Ag1.Security.Windows.Tests.Support;

namespace Ag1.Security.Windows.Tests.Secrets;

/// <summary>
/// The Host's vault against the real Credential Manager and DPAPI (P6.4 contract 5, AC-6.06; plan revision 90,
/// design notes C35). Each test keeps its credentials under a prefix of its own, never the
/// product's, and removes them after. A value of up to 2,048 bytes is a credential; a larger one is DPAPI ciphertext in
/// the journal, which opens only with the same entropy. The fingerprint is keyed per install.
/// </summary>
public sealed class WindowsVaultTests : IDisposable
{
    private const string Canary = "canary-c35-0123456789abcdef";

    private static readonly byte[] TestEntropy = "AG1 Sharp vault tests"u8.ToArray();

    private readonly string _prefix = $"AG1Sharp.Test/{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8))}";
    private readonly string _otherPrefix = $"AG1Sharp.Test/{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8))}";
    private readonly MemoryCipherStore _journal = new();
    private readonly Redactor _redactor = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        WindowsVault.Forget(_prefix);
        WindowsVault.Forget(_otherPrefix);
    }

    [Theory]
    [InlineData(0, 48)]
    [InlineData(48, 52)]
    [InlineData(48, 4096)]
    [InlineData(4096, 48)]
    [InlineData(4096, 4100)]
    public async Task A_rejected_journal_write_keeps_the_original_value_across_reopening(int before, int after)
    {
        const string name = "resilient";
        SecretStatus expected = SecretStatus.Absent;
        using (WindowsVault vault = Vault(_prefix))
        {
            if (before > 0)
            {
                using var original = new SecretValue(new string('a', before));
                expected = await vault.SetAsync(SecretNames.ProviderKind, name, original, Ct);
            }

            using var proposed = new SecretValue(new string('b', after));
            _journal.RefuseWrites = true;
            await Assert.ThrowsAsync<IOException>(() => vault.SetAsync(SecretNames.ProviderKind, name, proposed, Ct).AsTask());
        }

        using WindowsVault reopened = Vault(_prefix);
        Assert.Equal(expected, await reopened.StatusAsync(SecretNames.ProviderKind, name, Ct));
        using SecretValue? read = await reopened.TryGetAsync(name, Ct);
        if (before == 0)
        {
            Assert.Null(read);
        }
        else
        {
            Assert.True(read!.Use(span => span.SequenceEqual(new string('a', before))));
        }
    }

    [Theory]
    [InlineData(48)]
    [InlineData(4096)]
    public async Task A_delete_that_cannot_be_recorded_leaves_the_saved_value_available(int length)
    {
        using WindowsVault vault = Vault(_prefix);
        using var original = new SecretValue(new string('x', length));
        SecretStatus saved = await vault.SetAsync(SecretNames.ProviderKind, "remove", original, Ct);
        _journal.RefuseWrites = true;
        await Assert.ThrowsAsync<IOException>(() => vault.DeleteAsync(SecretNames.ProviderKind, "remove", Ct).AsTask());
        Assert.Equal(saved, await vault.StatusAsync(SecretNames.ProviderKind, "remove", Ct));

        _journal.RefuseWrites = false;
        Assert.True(await vault.DeleteAsync(SecretNames.ProviderKind, "remove", Ct));
        Assert.Equal(SecretStatus.Absent, await vault.StatusAsync(SecretNames.ProviderKind, "remove", Ct));
    }

    [Fact]
    public async Task A_lost_reply_after_retiring_an_encrypted_row_never_deletes_the_only_remaining_copy()
    {
        using WindowsVault vault = Vault(_prefix);
        using var old = new SecretValue(new string('x', 4_096));
        using var next = new SecretValue(Canary);
        _ = await vault.SetAsync(SecretNames.ProviderKind, "retired", old, Ct);
        _journal.LoseReply = true;
        await Assert.ThrowsAsync<IOException>(() => vault.SetAsync(SecretNames.ProviderKind, "retired", next, Ct).AsTask());
        using WindowsVault reopened = Vault(_prefix);
        using SecretValue? kept = await reopened.TryGetAsync("retired", Ct);
        Assert.True(kept!.Use(static chars => chars.SequenceEqual(Canary)));
    }

    [Fact]
    public async Task A_pending_credential_is_never_visible_on_a_failed_journal_commit()
    {
        using WindowsVault vault = Vault(_prefix);
        using var old = new SecretValue(new string('a', 80));
        using var next = new SecretValue(Canary);
        SecretStatus before = await vault.SetAsync(SecretNames.ProviderKind, "reading", old, Ct);
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _journal.PendingWrite = completion.Task;
        Task<SecretStatus> setting = vault.SetAsync(SecretNames.ProviderKind, "reading", next, Ct).AsTask();
        Assert.False(setting.IsCompleted);
        Task<SecretValue?> reading = vault.TryGetAsync("reading", Ct).AsTask();
        Task<SecretStatus> checking = vault.StatusAsync(SecretNames.ProviderKind, "reading", Ct).AsTask();
        completion.SetException(new IOException("Simulated journal failure."));
        await Assert.ThrowsAsync<IOException>(() => setting);
        Assert.Equal(before, await checking);
        using SecretValue? kept = await reading;
        Assert.True(kept!.Use(static chars => chars.SequenceEqual(new string('a', 80))));
    }

    [Theory]
    [InlineData(42)]
    [InlineData(4_096)]
    public async Task Only_one_change_can_claim_an_approved_version_of_a_key(int length)
    {
        using WindowsVault vault = Vault(_prefix);
        using var first = new SecretValue(new string('a', length));
        using var second = new SecretValue(new string('b', length));
        SecretStatus changed = await vault.SetIfUnchangedAsync(SecretNames.ProviderKind, "pair", first, SecretStatus.Absent, Ct);
        Ag1Exception stale = await Assert.ThrowsAsync<Ag1Exception>(() => vault.SetIfUnchangedAsync(SecretNames.ProviderKind, "pair", second, SecretStatus.Absent, Ct).AsTask());
        Assert.Equal(ErrorCodes.ApprovalStale, stale.Code);
        _ = await vault.SetIfUnchangedAsync(SecretNames.ProviderKind, "pair", second, changed, Ct);
        Ag1Exception blocked = await Assert.ThrowsAsync<Ag1Exception>(() => vault.DeleteIfUnchangedAsync(SecretNames.ProviderKind, "pair", changed, Ct).AsTask());
        Assert.Equal(ErrorCodes.ApprovalStale, blocked.Code);
        using SecretValue? kept = await vault.TryGetAsync("pair", Ct);
        Assert.True(kept!.Use(chars => chars.SequenceEqual(new string('b', length))));
    }

    [Fact]
    public async Task A_small_value_is_a_credential_that_reads_back_and_is_told_to_the_redactor()
    {
        using WindowsVault vault = Vault(_prefix);
        using var value = new SecretValue(Canary);

        SecretStatus set = await vault.SetAsync(SecretNames.ProviderKind, "anthropic", value, Ct);
        using SecretValue? read = await vault.TryGetAsync("anthropic", Ct);
        SecretStatus status = await vault.StatusAsync(SecretNames.ProviderKind, "anthropic", Ct);

        Assert.True(set.Present);
        Assert.Matches("^[0-9a-f]{8}$", set.Fingerprint);
        Assert.Equal(set, status);
        Assert.Equal(Canary, read!.Use(static span => new string(span)));
        Assert.Equal(Encoding.UTF8.GetBytes(Canary), CredentialStore.Read($"{_prefix}/provider/anthropic"));
        Assert.Null(_journal.Row(SecretNames.ProviderKind, "anthropic"));
        Assert.Equal([$"set provider/anthropic {set.Fingerprint}"], _journal.Records);
        Assert.Equal("key [redacted]", _redactor.Redact($"key {Canary}"));
    }

    [Fact]
    public async Task A_6_KiB_value_round_trips_through_DPAPI_its_row_is_not_the_plaintext_and_another_entropy_cannot_open_it()
    {
        // AC-6.06.
        string large = string.Concat(Enumerable.Repeat("0123456789abcdef", 384));
        using WindowsVault vault = Vault(_prefix);
        using var value = new SecretValue(large);

        SecretStatus set = await vault.SetAsync(SecretNames.ProviderKind, "large", value, Ct);
        byte[] row = _journal.Row(SecretNames.ProviderKind, "large")!;
        using SecretValue? read = await vault.TryGetAsync("large", Ct);
        using WindowsVault other = new(_journal, _redactor, _prefix, "another context"u8.ToArray());
        Ag1Exception refused = await Assert.ThrowsAsync<Ag1Exception>(async () => await other.TryGetAsync("large", Ct));

        Assert.Equal(6_144, large.Length);
        Assert.Equal(set, await vault.StatusAsync(SecretNames.ProviderKind, "large", Ct));
        Assert.Equal(large, read!.Use(static span => new string(span)));
        Assert.Null(CredentialStore.Read($"{_prefix}/provider/large"));
        Assert.False(row.AsSpan().IndexOf("0123456789abcdef"u8) >= 0);
        Assert.Equal(ErrorCodes.VaultFailed, refused.Code);
    }

    [Fact]
    public async Task A_value_that_changes_size_moves_and_leaves_no_copy_behind()
    {
        using WindowsVault vault = Vault(_prefix);
        using var large = new SecretValue(new string('x', CredentialStore.MaxBlob + 1));
        using var small = new SecretValue(Canary);

        await vault.SetAsync(SecretNames.ProviderKind, "anthropic", small, Ct);
        await vault.SetAsync(SecretNames.ProviderKind, "anthropic", large, Ct);
        bool credentialAfterLarge = CredentialStore.Read($"{_prefix}/provider/anthropic") is not null;
        await vault.SetAsync(SecretNames.ProviderKind, "anthropic", small, Ct);

        Assert.False(credentialAfterLarge);
        Assert.Null(_journal.Row(SecretNames.ProviderKind, "anthropic"));
        Assert.NotNull(CredentialStore.Read($"{_prefix}/provider/anthropic"));
    }

    [Fact]
    public async Task A_delete_removes_the_value_wherever_it_is_and_records_once_and_a_second_finds_nothing()
    {
        using WindowsVault vault = Vault(_prefix);
        using var value = new SecretValue(Canary);
        using var large = new SecretValue(new string('y', 4_000));
        await vault.SetAsync(SecretNames.ProviderKind, "anthropic", value, Ct);
        await vault.SetAsync(SecretNames.ProviderKind, "big", large, Ct);

        bool first = await vault.DeleteAsync(SecretNames.ProviderKind, "anthropic", Ct);
        bool firstLarge = await vault.DeleteAsync(SecretNames.ProviderKind, "big", Ct);
        bool second = await vault.DeleteAsync(SecretNames.ProviderKind, "anthropic", Ct);

        Assert.Equal((true, true, false), (first, firstLarge, second));
        Assert.Equal(SecretStatus.Absent, await vault.StatusAsync(SecretNames.ProviderKind, "anthropic", Ct));
        Assert.Equal(SecretStatus.Absent, await vault.StatusAsync(SecretNames.ProviderKind, "big", Ct));
        Assert.Null(await vault.TryGetAsync("anthropic", Ct));

        // Told to the redactor when it was stored, though it was never read back.
        Assert.Equal("[redacted]", _redactor.Redact(Canary));
        Assert.Equal(["deleted provider/anthropic", "deleted provider/big"], _journal.Records.Where(static record => record.StartsWith("deleted", StringComparison.Ordinal)), StringComparer.Ordinal);
    }

    [Fact]
    public async Task Equal_values_have_one_fingerprint_within_an_install_and_another_in_a_second_install()
    {
        using var value = new SecretValue(Canary);
        SecretStatus first;
        using (WindowsVault vault = Vault(_prefix))
        {
            first = await vault.SetAsync(SecretNames.ProviderKind, "anthropic", value, Ct);
        }

        using WindowsVault again = Vault(_prefix);
        using WindowsVault other = Vault(_otherPrefix);
        SecretStatus reopened = await again.StatusAsync(SecretNames.ProviderKind, "anthropic", Ct);
        SecretStatus elsewhere = await other.SetAsync(SecretNames.ProviderKind, "anthropic", value, Ct);

        Assert.Equal(first.Fingerprint, reopened.Fingerprint);
        Assert.NotEqual(first.Fingerprint, elsewhere.Fingerprint, StringComparer.Ordinal);
    }

    [Theory]
    [InlineData("provider", "anthropic", "1234567")]
    [InlineData("Provider", "anthropic", Canary)]
    [InlineData("provider", "", Canary)]
    [InlineData("provider", "a/b", Canary)]
    public async Task A_short_value_or_a_bad_name_is_refused_and_nothing_is_stored(string kind, string name, string text)
    {
        using WindowsVault vault = Vault(_prefix);
        using var value = new SecretValue(text);

        Ag1Exception refused = await Assert.ThrowsAsync<Ag1Exception>(async () => await vault.SetAsync(kind, name, value, Ct));

        Assert.Equal(ErrorCodes.SecretInvalid, refused.Code);
        Assert.Empty(_journal.Records);
        Assert.Empty(CredentialStore.List($"{_prefix}/*"));
        Assert.Equal(text, _redactor.Redact(text));
    }

    [Fact]
    public async Task A_value_over_64_KiB_is_refused()
    {
        using WindowsVault vault = Vault(_prefix);
        using var value = new SecretValue(new string('z', SecretNames.MaxValueBytes + 1));

        Ag1Exception refused = await Assert.ThrowsAsync<Ag1Exception>(async () => await vault.SetAsync("service", "account", value, Ct));

        Assert.Equal(ErrorCodes.SecretInvalid, refused.Code);
        Assert.Null(_journal.Row("service", "account"));
    }

    [Fact]
    public void An_install_is_named_by_its_data_directory_whatever_its_case_or_trailing_separator()
    {
        string data = Path.Combine(Path.GetTempPath(), "ag1s-vault-name");

        string prefix = WindowsVault.PrefixOf(data);

        Assert.Matches("^AG1Sharp/[0-9a-f]{8}$", prefix);
        Assert.Equal(prefix, WindowsVault.PrefixOf(data.ToUpperInvariant() + Path.DirectorySeparatorChar));
        Assert.NotEqual(prefix, WindowsVault.PrefixOf(data + "-other"), StringComparer.Ordinal);
    }

    private WindowsVault Vault(string prefix) => new(_journal, _redactor, prefix, TestEntropy);
}
