using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.GitHub;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.StateMachines;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing;
using Ag1.Testing.Models;
using Ag1.Tools.Catalog;

namespace Ag1.Kernel.Tests.Executor;

/// <summary>
/// The Kernel's own calls off the machine, <c>github</c> and <c>mcp_call</c>, when no answer arrives (SI-12; audit 2026-12-02 K1):
/// a change whose request may have left is of unknown effect, through a failure or a cancellation, and the model is told so and
/// never that it did not run; a read, or a request the Host refused before it left, fails with its code and no effect.
/// </summary>
public sealed class UnknownEffectTests
{
    private const string Comment = "{\"action\":\"issue_comment\",\"owner\":\"octo\",\"repo\":\"hello\",\"number\":7,\"body\":\"Fixed.\"}";
    private const string IssueView = "{\"action\":\"issue_view\",\"owner\":\"octo\",\"repo\":\"hello\",\"number\":7}";
    private const string Unknown = "It is not known whether it had an effect; check before relying on it.";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_github_write_whose_transfer_failed_is_interrupted_with_its_effect_unknown_and_the_model_is_told_to_check()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "github", Comment)), ModelScript.Say("I will check."), ModelScript.Say("Seen."));
        bench.GitHub = new ScriptedGitHub { Answer = static _ => throw new Ag1Exception(ErrorCodes.EgressTransferFailed, "The transfer failed or was stopped.") };
        await bench.SetModeAsync(SessionMode.Autonomous);
        bench.Presenter.Approve();
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("comment", Ct);
        _ = await session.PromptAsync("and now?", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        OperationId operation = Assert.Single(events.OfType<OpStarted>()).OperationId;
        Assert.Equal(TurnOutcome.EndTurn, result.Outcome);
        Assert.Equal(new OpInterrupted(operation, EffectCertainty.Unknown), Assert.Single(events.OfType<OpInterrupted>()));
        Assert.Empty(events.OfType<OpFailed>());
        Assert.Contains(RequestText.ErrorLine(ErrorCodes.ToolInterrupted, "The action was interrupted before its outcome arrived. " + Unknown), Assert.Single(bench.Model.Requests[1].ToolResults()).Content, StringComparison.Ordinal);

        // The next turn's tail names it as one whose effect is not known.
        Assert.Contains($"github ({operation}) - it is not known whether it took effect", bench.Model.Requests[2].Tail(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, "AG1-EGR-006")]
    [InlineData(true, "AG1-EGR-009")]
    [InlineData(false, "AG1-EGR-010")]
    public async Task A_github_request_refused_before_it_left_or_a_read_that_failed_fails_with_its_code_and_no_effect(bool write, string code)
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "github", write ? Comment : IssueView)), ModelScript.Say("Noted."));
        ErrorCode refusal = code switch
        {
            "AG1-EGR-006" => ErrorCodes.EgressNotAllowed,
            "AG1-EGR-009" => ErrorCodes.EgressConnectFailed,
            _ => ErrorCodes.EgressTransferFailed,
        };
        bench.GitHub = new ScriptedGitHub { Answer = _ => throw new Ag1Exception(refusal, "Refused.") };
        await bench.SetModeAsync(SessionMode.Autonomous);
        bench.Presenter.Approve();
        SessionActor session = await bench.StartSessionAsync();

        _ = await session.PromptAsync("go", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        OpFailed failed = Assert.Single(events.OfType<OpFailed>());
        Assert.Equal((code, EffectCertainty.None), (failed.ErrorCode, failed.Effect));
        Assert.Empty(events.OfType<OpInterrupted>());
    }

    [Fact]
    public async Task A_github_write_cancelled_while_its_request_is_out_is_cancelled_with_its_effect_unknown_never_reported_as_not_run()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "github", Comment)), ModelScript.Say("Checking."));
        var sending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bench.GitHub = new HangingGitHub(sending);
        await bench.SetModeAsync(SessionMode.Autonomous);
        bench.Presenter.Approve();
        SessionActor session = await bench.StartSessionAsync();

        Task<TurnResult> turn = session.PromptAsync("comment", Ct);
        await sending.Task.WaitAsync(Ct);
        session.CancelTurn();
        TurnResult result = await turn.WaitAsync(Ct);
        _ = await session.PromptAsync("what happened?", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        OperationId operation = Assert.Single(events.OfType<OpStarted>()).OperationId;
        Assert.Equal(TurnOutcome.Cancelled, result.Outcome);
        Assert.Equal(new OpCancelled(operation, EffectCertainty.Unknown), Assert.Single(events.OfType<OpCancelled>()));
        string told = Assert.Single(bench.Model.Requests[1].ToolResults()).Content;
        Assert.Contains(RequestText.ErrorLine(ErrorCodes.ToolCancelled, "The action was cancelled. " + Unknown), told, StringComparison.Ordinal);
        Assert.DoesNotContain("not run", told, StringComparison.Ordinal);
        Assert.Contains($"github ({operation}) - it is not known whether it took effect", bench.Model.Requests[1].Tail(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("write", true)]
    [InlineData("read", false)]
    public async Task An_mcp_call_whose_server_was_lost_is_of_unknown_effect_unless_the_owner_granted_it_as_a_read(string effect, bool unknown)
    {
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Call(("c1", "mcp_call", "{\"server\":\"writer\",\"tool\":\"save\"}")), ModelScript.Say("Noted."));
        var servers = new ScriptedMcpServers { Answer = static (_, _) => throw new IOException("The server's pipe broke.") };
        _ = servers.Grant("writer", "save", "allow", effect, ContainmentTier.Write);
        bench.Mcp = servers;
        bench.Tools.Environment = bench.Tools.Environment with { Tiers = [ContainmentTier.ReadOnly, ContainmentTier.Write, ContainmentTier.WriteNet] };
        await bench.SetModeAsync(SessionMode.Autonomous);
        bench.Presenter.Approve();
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("save it", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(TurnOutcome.EndTurn, result.Outcome);
        Assert.Single(servers.Calls);
        Assert.Equal(unknown, events.OfType<OpInterrupted>().Any(static interrupted => interrupted.Effect == EffectCertainty.Unknown));
        Assert.Equal(unknown ? 0 : 1, events.OfType<OpFailed>().Count());
    }

    [Fact]
    public async Task The_resolver_says_a_started_operation_is_of_unknown_effect_and_an_authorized_one_sent_nothing()
    {
        var record = new SessionRecord(new SessionId(0x5E5));
        var turn = new TurnId(0x7E);
        var catalog = ToolCatalog.CreateDefault();
        var resolver = new ToolResultResolver(record, catalog, new NoBlobs());
        ToolCallBlock started = new("call_0", "read", """{"path":"a.txt"}""");
        ToolCallBlock authorized = new("call_1", "read", """{"path":"b.txt"}""");
        Propose(record, turn, started, new OperationId(1), catalog);
        Propose(record, turn, authorized, new OperationId(2), catalog);
        record.Apply(new OpAuthorized(new OperationId(1), AuthorizationBasis.Policy));
        record.Apply(new OpStarted(new OperationId(1), new TicketId(1)));
        record.Apply(new OpAuthorized(new OperationId(2), AuthorizationBasis.Policy));

        ToolResult first = await resolver.ResolveAsync(turn, started, 1, Ct);
        ToolResult second = await resolver.ResolveAsync(turn, authorized, 1, Ct);

        Assert.Equal(RequestText.ErrorLine(ErrorCodes.ToolInterrupted, "The action started and its outcome was never recorded. " + Unknown) + "\n", first.Content);
        Assert.Equal(RequestText.ErrorLine(ErrorCodes.ToolNotRun, "The action was authorized, but it ended before it started: nothing was sent and nothing was changed.") + "\n", second.Content);
    }

    private static void Propose(SessionRecord record, TurnId turn, ToolCallBlock call, OperationId id, ToolCatalog catalog)
    {
        Assert.True(catalog.TryPrepare(call.Name, call.Arguments, out PreparedToolCall? prepared, out _));
        var key = ActionDigests.ComputeIdempotencyKey(record.SessionId, turn, ToolResultResolver.KeyCallId(call.Id, 1), ActionDigests.ComputeArgsDigest(call.Name, prepared.ArgsCanonical.Span));
        record.Apply(new OpProposed(id, call.Name, key, Domain.Primitives.Sha256Digest.Compute(Encoding.UTF8.GetBytes(call.Id))));
    }

    /// <summary>A GitHub whose request leaves and whose answer never comes, until the call is cancelled.</summary>
    private sealed class HangingGitHub(TaskCompletionSource sending) : IGitHub
    {
        public GitHubVerdict Decide(GitHubQuestion question) => GitHubDecision.Decide(GitHubAccessPolicy.Initial, model: null, GitHubFolder.None, question, targetPrivate: null);

        public async Task<GitHubResponse> SendAsync(OperationId operationId, GitHubRequest request, CancellationToken cancellationToken)
        {
            sending.TrySetResult();
            await Waiting.UntilCancelledAsync(cancellationToken);
            throw new OperationCanceledException(cancellationToken);
        }

        public GitHubFolder Folder => GitHubFolder.None;

        public Task<string?> DefaultBranchAsync(string repository, CancellationToken cancellationToken) => throw new NotSupportedException("not asked");

        public Task<GitHubPushed> PushAsync(OperationId operationId, GitHubPushOrder order, CancellationToken cancellationToken) => throw new NotSupportedException("not asked");

        public Task<GitHubFetched> FetchAsync(OperationId operationId, GitHubFetchOrder order, CancellationToken cancellationToken) => throw new NotSupportedException("not asked");

        public Task<GitHubChecksWait> WaitChecksAsync(OperationId operationId, string repository, string commit, TimeSpan most, CancellationToken cancellationToken) => throw new NotSupportedException("not asked");

        public void Link(string repository)
        {
        }
    }

    /// <summary>A blob store the resolver never reads in these cases.</summary>
    private sealed class NoBlobs : IBlobStore
    {
        public ValueTask<BlobReference> PutAsync(Stream content, CancellationToken cancellationToken) => throw new InvalidOperationException("not read");

        public ValueTask<Stream> OpenReadAsync(Domain.Primitives.Sha256Digest digest, CancellationToken cancellationToken) => throw new InvalidOperationException("not read");

        public ValueTask<bool> ExistsAsync(Domain.Primitives.Sha256Digest digest, CancellationToken cancellationToken) => throw new InvalidOperationException("not read");
    }
}
