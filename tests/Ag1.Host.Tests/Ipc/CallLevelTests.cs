using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.StateMachines;
using Ag1.Host.Events;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Journals;
using Ag1.Testing.Models;
using Ag1.Tools.Catalog;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// What each call amounted to on <c>conversation.read</c> (plan revision 77, design notes C22): a level
/// the Host derives from the operation's end, its receipt's error class and the catalog, with the catalog's note, and the
/// time of an ended turn.
/// </summary>
public sealed class CallLevelTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Interrupted_calls_and_cancelled_calls_have_distinct_outcomes(bool interrupted)
    {
        using TempJournal journal = TempJournal.Create();
        await using var writer = await journal.OpenWriterAsync();
        SessionId session = SessionId.New(journal.Ids);
        TurnId turn = TurnId.New(journal.Ids);
        OperationId operation = OperationId.New(journal.Ids);
        const string Arguments = """{"path":"notes.txt"}""";
        using var arguments = JsonDocument.Parse(Arguments);
        var catalog = ToolCatalog.CreateDefault();
        Assert.True(catalog.TryPrepare("read", arguments.RootElement, out PreparedToolCall? prepared, out _));
        var digest = ActionDigests.ComputeArgsDigest("read", prepared.ArgsCanonical.Span);
        var key = ActionDigests.ComputeIdempotencyKey(session, turn, ActionDigests.KeyedCallId("c1", 1), digest);
        var links = new CallLinks();
        links.Collect(new OpProposed(operation, "read", key, digest));
        links.Collect(interrupted ? new OpInterrupted(operation, EffectCertainty.Unknown) : new OpCancelled(operation, EffectCertainty.Unknown));

        var result = Assert.Single(await links.CallsAsync(session, turn, 1, true, ModelScript.Call(("c1", "read", Arguments)), catalog, writer.Blobs, Ct));
        Assert.Equal(operation, result.Call.Operation);
        Assert.Equal(interrupted ? CallOutcomes.Failed : CallOutcomes.Cancelled, result.Call.Outcome);
        Assert.Equal(interrupted ? ErrorCodes.ToolInterrupted.Value : null, result.Call.ErrorCode);
        Assert.Null(result.Receipt);
    }

    [Fact]
    public async Task Each_call_reads_with_its_level_and_a_success_that_found_nothing_with_its_note()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        await File.WriteAllTextAsync(Path.Combine(root, "notes.txt"), "hello\n", Ct);
        Directory.CreateDirectory(Path.Combine(root, "empty"));
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await owner.GrantAsync(root);
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(
            ModelScript.Call(
                ("c1", "read", """{"path":"notes.txt"}"""),
                ("c2", "read", """{"path":"missing.txt"}"""),
                ("c3", "read", """{"lines":3}"""),
                ("c4", "grep", """{"pattern":"absent-word"}"""),
                ("c5", "ls", """{"path":"empty"}""")),
            ModelScript.Say("Looked.")));

        await owner.PromptAsync(session.SessionId, "Look around.");

        ConversationBody read = await owner.CallAsync<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, new ConversationReadBody(session.SessionId, 1));
        IReadOnlyList<ConversationCallBody> calls = read.Turns[0].Answers[0].Calls!;

        // How each operation ended first, with its detail, so that a call the tool host never finished is named as that and not
        // as a wrong level (seen once under the full run's load at 4c176f6; design notes C0).
        Assert.Equal(
            [CallOutcomes.Done, CallOutcomes.Failed, CallOutcomes.Refused, CallOutcomes.Done, CallOutcomes.Done],
            calls.Select(static call => call.Outcome),
            StringComparer.Ordinal);
        Assert.Equal(
            [CallLevels.Complete, CallLevels.Failed, CallLevels.Failed, CallLevels.Notice, CallLevels.Notice],
            calls.Select(static call => call.Level),
            StringComparer.Ordinal);
        Assert.Equal(("No line matched.", "The folder is empty."), (calls[3].Detail, calls[4].Detail));
        Assert.Null(calls[0].Detail);
        Assert.True(read.Turns[0].ElapsedMs >= 0);
        Assert.Empty(read.Turns[0].Answers[1].Calls!);
    }

    [Fact]
    public async Task A_call_that_ran_says_how_long_it_ran_and_a_failure_its_code_and_one_that_never_ran_says_neither()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        await File.WriteAllTextAsync(Path.Combine(root, "notes.txt"), "hello\n", Ct);
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await owner.GrantAsync(root);
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(
            ModelScript.Call(("c1", "read", """{"path":"notes.txt"}"""), ("c2", "read", """{"path":"missing.txt"}"""), ("c3", "read", """{"lines":3}""")),
            ModelScript.Say("Looked.")));

        await owner.PromptAsync(session.SessionId, "Look.");

        IReadOnlyList<ConversationCallBody> calls = (await owner.CallAsync<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, new ConversationReadBody(session.SessionId, 1))).Turns[0].Answers[0].Calls!;
        Assert.Equal([CallOutcomes.Done, CallOutcomes.Failed, CallOutcomes.Refused], calls.Select(static call => call.Outcome), StringComparer.Ordinal);
        Assert.True(calls[0].ElapsedMs >= 0);
        Assert.True(calls[1].ElapsedMs >= 0);
        Assert.Null(calls[2].ElapsedMs);
        Assert.Null(calls[0].ErrorCode);
        Assert.StartsWith("AG1-", calls[1].ErrorCode, StringComparison.Ordinal);
        Assert.Contains(calls[1].ErrorCode!, calls[1].Detail, StringComparison.Ordinal);
        Assert.Null(calls[2].ErrorCode);
        Assert.All(calls, static call => Assert.Null(call.FullRights));
    }

    [Fact]
    public async Task A_denied_call_needs_attention_and_an_open_turn_has_no_time()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        owner.OnApproval = static shown => new ApprovalAnswerBody(shown.ApprovalId, shown.ActionDigest, ApprovalDecision.Deny, shown.DisplayDigests());
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());

        // Locked down since the access levels of 2026-12-03: the write must be asked about to be denied.
        await owner.SetModeAsync("locked-down");
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(
            ModelScript.Call(("c1", "write", """{"path":"a.txt","content":"x","expectedSha256":"absent"}""")),
            ModelScript.Say("Not written.")));

        await owner.PromptAsync(session.SessionId, "Write it.");

        ConversationBody read = await owner.CallAsync<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, new ConversationReadBody(session.SessionId, 1));
        ConversationCallBody call = Assert.Single(read.Turns[0].Answers[0].Calls!);
        Assert.Equal((CallOutcomes.Denied, CallLevels.Attention), (call.Outcome, call.Level));
    }

    [Theory]
    [InlineData(CallOutcomes.Done, null, null, CallLevels.Complete)]
    [InlineData(CallOutcomes.Done, null, "notice", CallLevels.Notice)]
    [InlineData(CallOutcomes.Done, null, "unavailable", CallLevels.Unavailable)]
    [InlineData(CallOutcomes.Failed, ErrorClass.External, null, CallLevels.Unavailable)]
    [InlineData(CallOutcomes.Failed, ErrorClass.Capacity, null, CallLevels.Attention)]
    [InlineData(CallOutcomes.Failed, ErrorClass.Policy, null, CallLevels.Attention)]
    [InlineData(CallOutcomes.Failed, ErrorClass.Validation, null, CallLevels.Failed)]
    [InlineData(CallOutcomes.Failed, ErrorClass.Containment, null, CallLevels.Failed)]
    [InlineData(CallOutcomes.Failed, null, null, CallLevels.Failed)]
    [InlineData(CallOutcomes.Denied, null, null, CallLevels.Attention)]
    [InlineData(CallOutcomes.Cancelled, null, null, CallLevels.Notice)]
    [InlineData(CallOutcomes.NotRun, null, null, CallLevels.Notice)]
    [InlineData(CallOutcomes.Refused, null, null, CallLevels.Failed)]
    [InlineData(CallOutcomes.Running, null, null, null)]
    public void The_level_follows_the_end_the_class_and_the_catalog(string outcome, ErrorClass? failure, string? said, string? level) =>
        Assert.Equal(level, ConversationReader.LevelOf(outcome, failure, said is null ? null : new ToolLevel(said, "note")));
}
