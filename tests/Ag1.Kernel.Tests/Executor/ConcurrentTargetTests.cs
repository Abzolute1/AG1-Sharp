using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using static Ag1.Kernel.Tests.Executor.KnownStateSetup;

namespace Ag1.Kernel.Tests.Executor;

/// <summary>Unrelated records often contain the same short line. Uniqueness now cannot establish identity then.</summary>
public sealed class ConcurrentTargetTests
{
    private const string Original = "service=rail\nstatus=pending\nowner=West\n";
    private const string Reassigned = "service=rail\nstatus=cancelled\nowner=East\nservice=ferry\nstatus=pending\nowner=West\n";
    private const string Renamed = "service=ferry\nstatus=pending\nowner=West\n";
    private const string Edit = """{"path":"delivery.txt","edits":[{"oldText":"status=pending","newText":"status=sent"}]}""";
    private const string Read = """{"path":"delivery.txt"}""";

    [Theory]
    [InlineData(Reassigned, false)]
    [InlineData(Reassigned, true)]
    [InlineData(Renamed, false)]
    [InlineData(Renamed, true)]
    public async Task A_match_which_now_belongs_to_another_record_is_not_edited(string replacement, bool readInSameBatch)
    {
        KernelBench? owner = null;
        var model = new ReactiveModel(
            _ => ModelScript.Call(("initial", "read", Read)),
            _ =>
            {
                owner!.Tools.Files["delivery.txt"] = replacement;
                return readInSameBatch
                    ? ModelScript.Call(("again", "read", Read), ("delayed", "edit", Edit))
                    : ModelScript.Call(("delayed", "edit", Edit));
            },
            _ => ModelScript.Say("Checking for conflicts."));
        await using KernelBench bench = await BenchAsync(model);
        owner = bench;
        bench.Tools.Files["delivery.txt"] = Original;
        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("Mark only rail as sent if it is pending.", Ct);

        Assert.Equal(replacement, bench.Tools.Files["delivery.txt"]);
        string result = model.Requests[^1].Messages.OfType<ToolResultMessage>().Last().Content;
        Assert.Contains(ErrorCodes.PathCasMismatch.Value, result, StringComparison.Ordinal);
        Assert.Contains("read", result, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ferry", result, StringComparison.Ordinal);
        IReadOnlyList<EventPayload> journal = await bench.EventsAsync(session.SessionId);
        Assert.Contains(journal.OfType<OpProposed>(), static proposal => proposal.Kind is "edit.refused");
        Assert.DoesNotContain(journal.OfType<OpProposed>(), static proposal => proposal.Kind is "edit");
        Assert.Empty(journal.OfType<ApprovalRequested>());
    }

    [Fact]
    public async Task An_earlier_answer_cannot_authorise_the_same_bytes_returning_after_a_new_read()
    {
        KernelBench? owner = null;
        var model = new ReactiveModel(
            _ => ModelScript.Call(("original", "write", """{"path":"delivery.txt","content":"service=ferry\nstatus=pending\nowner=West\n","expectedSha256":"absent"}""")),
            _ =>
            {
                owner!.Tools.Files["delivery.txt"] = Original;
                return ModelScript.Call(("read", "read", Read));
            },
            _ =>
            {
                owner!.Tools.Files["delivery.txt"] = Renamed;
                return ModelScript.Call(("later", "edit", Edit));
            },
            _ => ModelScript.Say("Checking for conflicts."));
        await using KernelBench bench = await BenchAsync(model);
        owner = bench;
        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("Prepare the file, then update rail only.", Ct);
        Assert.Equal(Renamed, bench.Tools.Files["delivery.txt"]);
        Assert.Contains(ErrorCodes.PathCasMismatch.Value, model.Requests[^1].Messages.OfType<ToolResultMessage>().Last().Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_matching_digest_on_a_different_path_in_the_same_answer_cannot_allow_the_change()
    {
        KernelBench? owner = null;
        var model = new ReactiveModel(
            _ => ModelScript.Call(("initial", "read", Read)),
            _ =>
            {
                owner!.Tools.Files["delivery.txt"] = Renamed;
                return ModelScript.Call(("unrelated", "write", """{"path":"other.txt","content":"service=ferry\nstatus=pending\nowner=West\n","expectedSha256":"absent"}"""),
                    ("delayed", "edit", Edit));
            },
            _ => ModelScript.Say("Checking for conflicts."));
        await using KernelBench bench = await BenchAsync(model);
        owner = bench;
        bench.Tools.Files["delivery.txt"] = Original;
        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("Prepare the other file, then update rail only.", Ct);
        Assert.Equal(Renamed, bench.Tools.Files["other.txt"]);
        Assert.Equal(Renamed, bench.Tools.Files["delivery.txt"]);
        Assert.Contains(ErrorCodes.PathCasMismatch.Value, model.Requests[^1].Messages.OfType<ToolResultMessage>().Last().Content, StringComparison.Ordinal);
    }
}
