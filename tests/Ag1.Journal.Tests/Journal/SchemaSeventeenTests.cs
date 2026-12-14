using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Journal.Tests.Support;

namespace Ag1.Journal.Tests.Journal;

/// <summary>
/// Journal schema version 17 (skills of 2026-12-10): it changes no table and admits <c>skill.loaded</c> and <c>skill.suggested</c>. A
/// version 16 journal, plan mode's, is refused as too old until the next writer stamps it, with nothing of it changed, and then takes the
/// skills' events.
/// </summary>
public sealed class SchemaSeventeenTests : GoalJournalTest
{
    [Fact]
    public async Task A_version_16_journal_is_upgraded_by_the_next_writer_and_then_takes_the_skills_events()
    {
        await StartGoalAsync(Contracts.Events.GoalMode.PlanFirst);
        await Writer.DisposeAsync();
        using (var tamper = new Tamper(Journal))
        {
            SchemaSeventeenSql.DowngradeToVersionSixteen(Journal);
            Assert.True(tamper.HasTable("plan_revisions"));
        }

        Assert.Equal(ErrorCodes.JournalSchemaTooOld, Journal.Verify().FailureCode);
        await ReopenAsync();
        Assert.True(Journal.Verify().IsValid, Journal.Verify().Detail);
        await Session.AppendAsync(new SkillSuggested(["release-notes"]));
        await Session.AppendAsync(new SkillLoaded("release-notes", SkillTriggers.Owner, Sha256Digest.Compute("release-notes"u8), 120));
        await ReopenAsync();
        JournalAssert.Valid(Journal);
    }
}
