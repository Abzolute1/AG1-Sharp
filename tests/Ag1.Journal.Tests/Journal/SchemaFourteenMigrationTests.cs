using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Journal.Rows;
using Ag1.Journal.Tests.Support;

namespace Ag1.Journal.Tests.Journal;

/// <summary>
/// Journal schema version 14 (row D-P8-124, 2026-12-05): a version 13 journal is upgraded by the next writer; a child it spawned under
/// 12 turns, 300 seconds and 200,000 tokens keeps those limits and goes on within them, and a child spawned afterwards without limits
/// checkpoints past them.
/// </summary>
public sealed class SchemaFourteenMigrationTests : GoalJournalTest
{
    [Fact]
    public async Task A_version_13_journals_child_keeps_its_old_limits_after_the_upgrade_and_a_new_child_runs_without_any()
    {
        var old = new SubagentLimits(12, 300_000, 200_000);
        SubagentSpawned earlier = await SpawnAsync(old);
        await Session.AppendAsync(new SubagentRunning(earlier.SubagentId, 1));
        await Session.AppendAsync(new SubagentCheckpointed(earlier.SubagentId, 5, "Read the build script.", []));
        await Writer.DisposeAsync();
        using (var tamper = new Tamper(Journal))
        {
            tamper.DowngradeToVersionThirteen();
            Assert.False(tamper.HasColumn("subagents", "limit_turns_none"));
        }

        Assert.Equal(ErrorCodes.JournalSchemaTooOld, Journal.Verify().FailureCode);
        await ReopenAsync();
        Assert.True(Journal.Verify().IsValid, Journal.Verify().Detail);
        await Session.AppendAsync(new SessionResumed());

        // The old child, suspended by the restart, keeps its limits, and resumed, its turns stay bounded by them.
        SubagentRow kept = Assert.Single(await SubagentsAsync());
        Assert.Equal((old, true, 5, SubagentState.Suspended), (kept.Limits, kept.Limits.LimitsTurns, kept.Turns, kept.State));
        await Session.AppendAsync(new SubagentRunning(earlier.SubagentId, 2));
        await Session.AppendAsync(new SubagentCheckpointed(earlier.SubagentId, 12, "Found the failing test.", []));
        await Session.AppendAsync(new SubagentRunning(earlier.SubagentId, 2));
        await RejectedAsync(ErrorCodes.PayloadInvalid, new SubagentCheckpointed(earlier.SubagentId, 13, "One more.", []));

        // A child spawned now has no limit; the last check rebuilds the projections from the events and compares them row for row.
        SubagentSpawned unlimited = await SpawnAsync(SubagentLimits.Of(null));
        await Session.AppendAsync(new SubagentRunning(unlimited.SubagentId, 1));
        await Session.AppendAsync(new SubagentCheckpointed(unlimited.SubagentId, 40, "Forty requests in.", []));
        await ReopenAsync();

        IReadOnlyList<SubagentRow> rows = await SubagentsAsync();
        Assert.Equal(old, rows.Single(row => row.SubagentId == earlier.SubagentId).Limits);
        SubagentRow free = rows.Single(row => row.SubagentId == unlimited.SubagentId);
        Assert.Equal((SubagentLimits.Of(null), false, 40), (free.Limits, free.Limits.LimitsTurns, free.Turns));
        JournalAssert.Valid(Journal);
    }

    private async Task<SubagentSpawned> SpawnAsync(SubagentLimits limits)
    {
        OperationId task = await Session.StartNewOperationAsync("task");
        string hex = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(task.ToString())));
        SubagentId id = SubagentId.FromValue(UInt128.Parse(hex[..32], NumberStyles.HexNumber, CultureInfo.InvariantCulture));
        var spawned = new SubagentSpawned(id, task, SubagentProfile.Explore, SessionId.New(Journal.Ids), limits);
        await Session.AppendAsync(spawned);
        await Session.ForNewSession(spawned.ChildSessionId)
            .AppendAsync(new SessionCreated(Session.WorkspaceId, Session.Policy, ParentSessionId: Session.SessionId, SubagentId: spawned.SubagentId));
        return spawned;
    }

    private async Task<IReadOnlyList<SubagentRow>> SubagentsAsync()
    {
        await using JournalReader reader = Journal.OpenReader();
        return await reader.ListSubagentsAsync(Session.SessionId, Ct);
    }
}
