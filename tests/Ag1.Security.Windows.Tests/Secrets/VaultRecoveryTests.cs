using System.Security.Cryptography;
using System.Text;
using Ag1.Domain.Errors;
using Ag1.Domain.Secrets;
using Ag1.Security.Windows.Secrets;
using Ag1.Security.Windows.Tests.Support;

namespace Ag1.Security.Windows.Tests.Secrets;

/// <summary>Leave the staged credential behind on either side of the durable write, then recover in a new vault.</summary>
public sealed class VaultRecoveryTests : IDisposable
{
    private const string Kind = SecretNames.ProviderKind;
    private const string Name = "restart";
    private readonly string _prefix = $"AG1Sharp.Test/{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8))}";
    private readonly MemoryCipherStore _journal = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => WindowsVault.Forget(_prefix);

    [Theory]
    [InlineData(0, 2048, false)]
    [InlineData(0, 2048, true)]
    [InlineData(0, 4097, false)]
    [InlineData(0, 4097, true)]
    [InlineData(48, 2048, false)]
    [InlineData(48, 2048, true)]
    [InlineData(48, 4097, false)]
    [InlineData(48, 4097, true)]
    [InlineData(48, 0, false)]
    [InlineData(48, 0, true)]
    [InlineData(4096, 2048, false)]
    [InlineData(4096, 2048, true)]
    [InlineData(4096, 4097, false)]
    [InlineData(4096, 4097, true)]
    [InlineData(4096, 0, false)]
    [InlineData(4096, 0, true)]
    public async Task Restart_uses_exactly_the_committed_change_and_consumes_its_stage_once(int before, int after, bool committed)
    {
        _ = await InterruptAsync(before, after, committed);
        string expected = committed ? new string('b', after) : new string('a', before);
        int writes = _journal.Records.Count;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            using WindowsVault recovered = Open();
            using SecretValue? value = await recovered.TryGetAsync(Name, Ct);
            if (expected.Length == 0)
            {
                Assert.Null(value);
            }
            else
            {
                Assert.True(value!.Use(span => span.SequenceEqual(expected)));
            }

            Assert.Equal(expected.Length != 0, (await recovered.StatusAsync(Kind, Name, Ct)).Present);
            Assert.Empty(Stages());
            Assert.Equal(writes, _journal.Records.Count);
        }
    }

    [Fact]
    public async Task A_lost_reply_after_publish_can_be_recovered_again_without_replacing_the_journal_event()
    {
        _ = await InterruptAsync(48, 72, committed: true);
        string expected = new('b', 72);
        CredentialStore.Write($"{_prefix}/{Kind}/{Name}", Encoding.UTF8.GetBytes(expected));

        using WindowsVault recovered = Open();
        Assert.True((await recovered.StatusAsync(Kind, Name, Ct)).Present);
        Assert.Empty(Stages());
        using SecretValue? value = await recovered.TryGetAsync(Name, Ct);
        Assert.True(value!.Use(span => span.SequenceEqual(expected)));
        Assert.Equal(2, _journal.Records.Count);
    }

    [Fact]
    public async Task An_unverifiable_replacement_never_publishes_or_falls_back_to_a_retired_key()
    {
        string stage = await InterruptAsync(48, 72, committed: true);
        CredentialStore.Write(stage, "unrelated synthetic value"u8);
        using WindowsVault recovered = Open();
        Ag1Exception error = await Assert.ThrowsAsync<Ag1Exception>(() => recovered.TryGetAsync(Name, Ct).AsTask());
        Assert.Equal(ErrorCodes.VaultFailed, error.Code);
        Assert.Equal(stage, Assert.Single(Stages()));

        CredentialStore.Write(stage, Encoding.UTF8.GetBytes(new string('b', 72)));
        using SecretValue? value = await recovered.TryGetAsync(Name, Ct);
        Assert.True(value!.Use(span => span.SequenceEqual(new string('b', 72))));
        Assert.Empty(Stages());
    }

    [Fact]
    public async Task Recovery_precedes_a_new_conditional_write_and_ignores_unrelated_records()
    {
        _ = await InterruptAsync(4096, 0, committed: true);
        CredentialStore.Write($"{_prefix}/@pending/not-an-event", "unrelated"u8);
        using WindowsVault recovered = Open();
        using var next = new SecretValue("synthetic next value");
        Assert.True((await recovered.SetIfUnchangedAsync(Kind, Name, next, SecretStatus.Absent, Ct)).Present);
        Assert.Equal($"{_prefix}/@pending/not-an-event", Assert.Single(Stages()));
        Assert.Equal(3, _journal.Records.Count);
    }

    [Fact]
    public async Task The_install_fingerprint_key_cannot_be_used_as_a_user_credential()
    {
        using WindowsVault vault = Open();
        using var value = new SecretValue("synthetic value");
        SecretStatus original = await vault.SetAsync(Kind, Name, value, Ct);

        Assert.Equal(ErrorCodes.SecretInvalid, (await Assert.ThrowsAsync<Ag1Exception>(() => vault.SetAsync("install", "fingerprint-key", value, Ct).AsTask())).Code);
        Assert.Equal(ErrorCodes.SecretInvalid, (await Assert.ThrowsAsync<Ag1Exception>(() => vault.DeleteAsync("install", "fingerprint-key", Ct).AsTask())).Code);
        using WindowsVault reopened = Open();
        Assert.Equal(original, await reopened.StatusAsync(Kind, Name, Ct));
    }

    private async Task<string> InterruptAsync(int before, int after, bool committed)
    {
        using WindowsVault vault = Open();
        if (before != 0)
        {
            using var original = new SecretValue(new string('a', before));
            await vault.SetAsync(Kind, Name, original, Ct);
        }

        _journal.RefuseWrites = !committed;
        _journal.LoseReply = committed;
        _journal.RecoveryUnavailable = true;
        if (after == 0)
        {
            await Assert.ThrowsAsync<IOException>(() => vault.DeleteAsync(Kind, Name, Ct).AsTask());
        }
        else
        {
            using var proposal = new SecretValue(new string('b', after));
            await Assert.ThrowsAsync<IOException>(() => vault.SetAsync(Kind, Name, proposal, Ct).AsTask());
        }

        _journal.RefuseWrites = false;
        _journal.LoseReply = false;
        _journal.RecoveryUnavailable = false;
        return Assert.Single(Stages());
    }

    private WindowsVault Open() => new(_journal, new Redactor(), _prefix, "recovery test"u8.ToArray());

    private IReadOnlyList<string> Stages() => CredentialStore.List($"{_prefix}/@pending/*");
}
