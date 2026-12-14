using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Testing.Journals;

namespace Ag1.Journal.Tests.Support;

/// <summary>Assertions shared by the journal tests.</summary>
internal static class JournalAssert
{
    /// <summary>
    /// Asserts that <paramref name="action"/> fails with <paramref name="expected"/> and that the journal's head
    /// is exactly what it was, i.e. nothing was appended.
    /// </summary>
    public static async Task<Ag1Exception> RejectedAsync(TempJournal journal, ErrorCode expected, Func<Task> action)
    {
        JournalHead before = await HeadAsync(journal);

        Ag1Exception error = await Assert.ThrowsAnyAsync<Ag1Exception>(action);

        Assert.True(expected == error.Code, $"expected {expected} but got {error.Code}: {error.Message}");
        Assert.Equal(before, await HeadAsync(journal));
        return error;
    }

    /// <summary>Reads the head through a separate read-only connection.</summary>
    public static async Task<JournalHead> HeadAsync(TempJournal journal)
    {
        await using JournalReader reader = journal.OpenReader();
        return await reader.GetHeadAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>Asserts that full verification passes: chain, payloads, and projections equal to a rebuild.</summary>
    public static JournalVerification Valid(TempJournal journal)
    {
        JournalVerification verification = journal.Verify();
        Assert.True(verification.IsValid, $"{verification.FailureCode} at {verification.FirstBadSeq}: {verification.Detail}");
        return verification;
    }
}
