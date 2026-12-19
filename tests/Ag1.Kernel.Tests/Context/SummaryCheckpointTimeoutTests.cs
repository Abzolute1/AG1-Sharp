using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Kernel.Context.Compaction;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Tests.Context;

/// <summary>
/// A fallback compaction must retain an unresolved shell timeout. Without this checkpoint fact, a new goal turn can
/// rediscover the same hung test after compaction and spend its next request repeating it.
/// </summary>
public sealed class SummaryCheckpointTimeoutTests
{
    [Fact]
    public void A_current_shell_timeout_is_kept_as_a_failed_approach_until_a_source_edit()
    {
        var record = new SessionRecord(new SessionId(1));
        Sha256Digest timeout = Sha256Digest.Compute("timeout"u8);
        var shell = new OperationId(1);
        record.Apply(new OpProposed(shell, "shell", Sha256Digest.Compute("shell"u8), Sha256Digest.Compute("node --test"u8)));
        record.Apply(new OpFailed(shell, timeout, EffectCertainty.None, ErrorCodes.ToolTimedOut.Value));

        using JsonDocument current = JsonDocument.Parse(SummaryCheckpoint.Build(record, [], previous: null).GetRawText());
        string currentFact = Assert.Single(SummaryChecks.Strings(current.RootElement, "failedApproaches"));
        Assert.Contains("shell command timed out", currentFact, StringComparison.Ordinal);
        Assert.Contains("Do not rerun the same test", currentFact, StringComparison.Ordinal);

        var failedWrite = new OperationId(2);
        record.Apply(new OpProposed(failedWrite, "edit", Sha256Digest.Compute("edit"u8), Sha256Digest.Compute("attempt"u8)));
        record.Apply(new OpFailed(failedWrite, timeout, EffectCertainty.None, ErrorCodes.ToolTimedOut.Value));
        using JsonDocument supplied = JsonDocument.Parse("""{"failedApproaches":[],"nextSteps":["done"],"decisions":["superseded"]}""");
        JsonElement enriched = SummaryCheckpoint.WithCurrentTimeout(record, supplied.RootElement);
        Assert.Equal(currentFact, Assert.Single(SummaryChecks.Strings(enriched, "failedApproaches")));

        var todo = new TodoItemId(1);
        var decision = new TaskEntryId(1);
        record.Apply(new TodoAdded(todo, "done", 0));
        record.Apply(new TodoUpdated(todo, Status: TodoStatus.Done));
        record.Apply(new TaskAdded(decision, TaskEntryKind.Decision, "superseded", []));
        record.Apply(new TaskResolved(decision));
        var write = new OperationId(3);
        record.Apply(new OpProposed(write, "write", Sha256Digest.Compute("write"u8), Sha256Digest.Compute("repair"u8)));
        record.Apply(new OpSucceeded(write, Sha256Digest.Compute("written"u8), EffectCertainty.Committed));

        using JsonDocument repaired = JsonDocument.Parse(SummaryCheckpoint.Build(record, [], enriched).GetRawText());
        Assert.Empty(SummaryChecks.Strings(repaired.RootElement, "failedApproaches"));
        Assert.Empty(SummaryChecks.Strings(repaired.RootElement, "nextSteps"));
        Assert.Empty(SummaryChecks.Strings(repaired.RootElement, "decisions"));
        Assert.Empty(SummaryChecks.Strings(SummaryCheckpoint.WithCurrentTimeout(record, enriched), "failedApproaches"));
    }
}
