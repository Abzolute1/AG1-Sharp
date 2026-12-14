using Ag1.Domain.Errors;
using Ag1.Journal.Tests.Support;

namespace Ag1.Journal.Tests.Journal;

/// <summary>
/// Journal schema version 18 (owner memory of 2026-12-12): it changes no table and admits the owner's own <c>memory.written</c> on the policy
/// stream. A version 17 journal is refused as too old until the next writer stamps it, with nothing of it changed, and is then valid.
/// </summary>
public sealed class SchemaEighteenTests : GoalJournalTest
{
    [Fact]
    public async Task A_version_17_journal_is_upgraded_by_the_next_writer_and_then_verifies()
    {
        await StartGoalAsync(Contracts.Events.GoalMode.PlanFirst);
        await Writer.DisposeAsync();
        using (var tamper = new Tamper(Journal))
        {
            SchemaEighteenSql.DowngradeToVersionSeventeen(Journal);
            Assert.True(tamper.HasTable("memory_docs"));
        }

        Assert.Equal(ErrorCodes.JournalSchemaTooOld, Journal.Verify().FailureCode);
        await ReopenAsync();
        Assert.True(Journal.Verify().IsValid, Journal.Verify().Detail);
        await ReopenAsync();
        JournalAssert.Valid(Journal);
    }
}
