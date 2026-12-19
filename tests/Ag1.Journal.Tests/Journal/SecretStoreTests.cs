using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.Secrets;
using Ag1.Journal.Tests.Support;
using Ag1.Testing.Journals;

namespace Ag1.Journal.Tests.Journal;

/// <summary>
/// The journal's side of the vault (journal schema 8; plan revision 90, design notes C35): a large
/// value's ciphertext in the <c>secrets</c> table and, in the same transaction, <c>secret.set</c> or <c>secret.deleted</c>
/// on the journal's own stream, carrying a fingerprint and never a value. The table is no projection, so a journal that
/// holds such events still verifies; a version 7 journal gains the table from the next writer, every event unchanged.
/// </summary>
public sealed class SecretStoreTests
{
    private static readonly byte[] Cipher = [0x01, 0x02, 0x03, 0xfe];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_reserved_id_matches_only_the_change_that_committed_and_survives_the_next_epoch()
    {
        using TempJournal journal = TempJournal.Create();
        SecretChange deletion;
        await using (JournalWriter writer = await journal.OpenWriterAsync())
        {
            ISecretCipherStore store = writer;
            Assert.Null(await store.LastChangeAsync(Ct));
            var set = new SecretChange(store.NewChangeId(), "provider", "a", "a1b2c3d4");
            await store.CommitAsync(set, Cipher, Ct);
            Assert.Equal(set, await store.LastChangeAsync(Ct));

            deletion = new SecretChange(store.NewChangeId(), "provider", "a", null);
            Assert.NotEqual(set.Id, deletion.Id);
            await Assert.ThrowsAsync<ArgumentException>(() => store.CommitAsync(deletion, Cipher, Ct).AsTask());
            Assert.Equal(set, await store.LastChangeAsync(Ct));
            await store.CommitAsync(deletion, null, Ct);
        }

        await using JournalWriter reopened = await journal.OpenWriterAsync();
        ISecretCipherStore next = reopened;
        Assert.Equal(deletion, await next.LastChangeAsync(Ct));
        Assert.Null(await next.FindAsync("provider", "a", Ct));
        await next.SetAsync("provider", "b", null, "0badc0de", Ct);
        SecretChange? latest = await next.LastChangeAsync(Ct);
        Assert.NotNull(latest);
        Assert.NotEqual(deletion.Id, latest.Id);
        Assert.Equal(("provider", "b", "0badc0de"), (latest.Kind, latest.Name, latest.Fingerprint));
    }

    [Fact]
    public async Task A_read_only_journal_cannot_authorize_a_pending_vault_change()
    {
        using TempJournal journal = TempJournal.Create();
        await using (JournalWriter writer = await journal.OpenWriterAsync())
        {
            await ((ISecretCipherStore)writer).SetAsync("provider", "a", null, "a1b2c3d4", Ct);
        }

        var refusal = new JournalException(ErrorCodes.HashChainBroken, "Read-only fixture.");
        await using JournalWriter readOnly = await journal.OpenReadOnlyAsync(refusal);
        JournalException error = await Assert.ThrowsAsync<JournalException>(() => ((ISecretCipherStore)readOnly).LastChangeAsync(Ct).AsTask());
        Assert.Equal(ErrorCodes.JournalReadOnly, error.Code);
    }

    [Fact]
    public async Task A_set_keeps_the_ciphertext_and_records_it_on_the_journal_stream_and_a_delete_removes_both()
    {
        using TempJournal journal = TempJournal.Create();
        byte[]? kept;
        byte[]? afterSmall;
        byte[]? afterDelete;
        await using (JournalWriter writer = await journal.OpenWriterAsync())
        {
            ISecretCipherStore store = writer;
            await store.SetAsync("provider", "anthropic", Cipher, "a1b2c3d4", Ct);
            kept = await store.FindAsync("provider", "anthropic", Ct);
            await store.SetAsync("provider", "anthropic", ciphertext: null, "0badc0de", Ct);
            afterSmall = await store.FindAsync("provider", "anthropic", Ct);
            await store.SetAsync("provider", "other", Cipher, "11112222", Ct);
            await store.DeletedAsync("provider", "other", Ct);
            afterDelete = await store.FindAsync("provider", "other", Ct);
        }

        Assert.Equal(Cipher, kept);
        Assert.Null(afterSmall);
        Assert.Null(afterDelete);
        IReadOnlyList<JournalEvent> stored = await ReadAllAsync(journal);
        JournalEvent[] secrets = [.. stored.Where(static row => row.Type.StartsWith("secret.", StringComparison.Ordinal))];
        Assert.All(secrets, static row => Assert.Equal(StreamId.Journal, row.Stream));
        Assert.Equal(
            [new SecretSet("provider", "anthropic", "a1b2c3d4"), new SecretSet("provider", "anthropic", "0badc0de"), new SecretSet("provider", "other", "11112222"), new SecretDeleted("provider", "other")],
            secrets.Select(static row => EventRegistry.Decode(row.Type, row.SchemaVersion, row.Payload.Span)));
        JournalVerification verified = journal.Verify();
        Assert.True(verified.IsValid, verified.Detail);
    }

    [Fact]
    public async Task A_name_beyond_the_tables_check_is_refused_as_a_constraint_and_nothing_is_recorded()
    {
        // The vault refuses such a name before it gets here; the table's check is the second line.
        using TempJournal journal = TempJournal.Create();
        JournalException refused;
        await using (JournalWriter writer = await journal.OpenWriterAsync())
        {
            ISecretCipherStore store = writer;
            refused = await Assert.ThrowsAsync<JournalException>(async () => await store.SetAsync("provider", new string('n', 129), Cipher, "a1b2c3d4", Ct));
        }

        // A check is not a duplicate (audit J14): only a primary-key or unique violation is EntityAlreadyExists.
        Assert.Equal(ErrorCodes.PreconditionViolated, refused.Code);
        Assert.Contains("SQLite 19, extended 275", refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(await ReadAllAsync(journal), static row => row.Type.StartsWith("secret.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_version_7_journal_is_upgraded_by_the_next_writer_with_an_empty_vault_table_and_hello_off()
    {
        using TempJournal journal = TempJournal.Create();
        await using (JournalWriter writer = await journal.OpenWriterAsync())
        {
            SessionScript script = await SessionScript.CreateAsync(writer, journal.Ids, journal.Clock);
            await script.SucceedAsync(await script.StartNewOperationAsync());
        }

        using (var tamper = new Tamper(journal))
        {
            tamper.DowngradeToVersionSeven();
            Assert.False(tamper.HasColumn("secrets", "ciphertext"));
            Assert.False(tamper.HasColumn("policy", "hello_required"));
        }

        Assert.Equal(ErrorCodes.JournalSchemaTooOld, journal.Verify().FailureCode);
        IReadOnlyList<JournalEvent> written = await ReadAllAsync(journal);

        byte[]? found;
        await using (JournalWriter writer = await journal.OpenWriterAsync())
        {
            found = await ((ISecretCipherStore)writer).FindAsync("provider", "anthropic", Ct);
        }

        using (var tamper = new Tamper(journal))
        {
            Assert.True(tamper.HasColumn("secrets", "ciphertext"));
            Assert.True(tamper.HasColumn("policy", "hello_required"));
        }

        Assert.Null(found);
        Assert.Equal(written.Select(static row => row.Hash), (await ReadAllAsync(journal)).Take(written.Count).Select(static row => row.Hash));
        Assert.True(journal.Verify().IsValid, journal.Verify().Detail);
    }

    private static async Task<IReadOnlyList<JournalEvent>> ReadAllAsync(TempJournal journal)
    {
        await using JournalReader reader = journal.OpenReader();
        return await reader.ReadAsync(new Seq(1), JournalReader.MaxPageSize, Ct);
    }
}
