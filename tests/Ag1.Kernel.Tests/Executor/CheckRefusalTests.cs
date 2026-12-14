using System.Text;
using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Verification;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;
using static Ag1.Kernel.Tests.Support.CheckBench;

namespace Ag1.Kernel.Tests.Executor;

/// <summary>
/// What keeps a <c>check</c> from running or from leaving a receipt (design spec P4.4 contract 8; plan revisions 40
/// to 42, design notes R7, R8, R11 and R12): a check that cannot run is one read-only refusal
/// that runs nothing and asks nobody; a revision that cannot be computed fails the check before it is sent, or leaves
/// the run without a receipt; <c>.ag1s/verify.json</c> verifiers await approval and an invalid file refuses every
/// check; a run the tool host refused has no receipt.
/// </summary>
public sealed class CheckRefusalTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_check_that_cannot_run_is_one_read_only_refusal_that_runs_nothing_and_asks_nobody()
    {
        var model = new ReactiveModel(
            _ => Call("check", """{"kind":"test","verifier":"node"}"""),
            _ => Call("check", """{"kind":"test"}"""),
            _ => Call("check", """{"kind":"test","verifier":"go"}"""),
            _ => Call("check", """{"kind":"test","verifier":"dotnet","release":["art_0000000000000000000000000000beef"]}"""),
            _ => Call("check", """{"kind":"test","verifier":"dotnet","release":["not an id"]}"""),
            _ => ModelScript.Say("Could not check."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ShowEveryTool();
        bench.ModelOverride = model;
        bench.Tools.Environment = Environment("dotnet.exe", "python.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        bench.Tools.Files["package.json"] = "{}";
        bench.Tools.Files["pytest.ini"] = string.Empty;
        SessionActor session = await bench.StartSessionAsync();

        // The session is in the default mode, where an Execute call asks: none of these reaches the approver.
        await session.PromptAsync("verify", Ct);

        Assert.Empty(bench.Presenter.Shown);
        Assert.Empty(bench.Tools.ToolCalls);
        Assert.Equal(0, bench.Tools.Revisions);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(5, events.OfType<OpProposed>().Count(static proposed => proposed.Kind is "check.refused"));
        Assert.DoesNotContain(events.OfType<OpProposed>(), static proposed => proposed.Kind is "check");
        Assert.Empty(events.OfType<VerificationRecorded>());
        Assert.Equal(
            [ErrorCodes.VerifierUnavailable.Value, ErrorCodes.ToolArgumentsInvalid.Value, ErrorCodes.ToolArgumentsInvalid.Value, ErrorCodes.ToolArgumentsInvalid.Value, ErrorCodes.ToolArgumentsInvalid.Value],
            events.OfType<OpFailed>().Select(static failed => failed.ErrorCode),
            StringComparer.Ordinal);

        Assert.Contains("The verifier node is unavailable: npm.cmd is in no toolchain granted to this workspace. The owner can grant its toolchain.", Result(model, 1), StringComparison.Ordinal);
        Assert.Contains("Several active verifiers have a test command; name one of: dotnet, python.", Result(model, 2), StringComparison.Ordinal);
        Assert.Contains("no active verifier go with a test command; the active ones are: dotnet, python.", Result(model, 3), StringComparison.Ordinal);
        Assert.Contains("release names art_0000000000000000000000000000beef, which is not an artifact leased in this session; nothing was run.", Result(model, 4), StringComparison.Ordinal);
        Assert.Contains("release names not an id, which is not an artifact leased in this session", Result(model, 5), StringComparison.Ordinal);
        Assert.DoesNotContain("receipt", Result(model, 1), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_check_whose_detection_fails_or_whose_command_script_has_no_pinned_cmd_is_refused()
    {
        var model = new ReactiveModel(
            _ => Call("check", """{"kind":"test"}"""),
            _ => Call("check", """{"kind":"test"}"""),
            _ => ModelScript.Say("Could not check."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ShowEveryTool();
        await AutonomousAsync(bench, model, "npm.cmd");
        bench.Tools.Files["package.json"] = "{}";
        int detections = 0;
        bench.Tools.On("detect", call => ValueTask.FromResult(detections++ == 0
            ? ScriptedToolHost.Failed(call, ErrorCodes.PathIoFailed, "The root could not be listed.")
            : ScriptedToolHost.Succeeded(call, """{"markers":["package.json"],"scripts":[],"cmakeDirectories":[]}""")));
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("verify", Ct);

        Assert.Empty(bench.Tools.ToolCalls);
        Assert.Contains("The workspace's verifiers could not be detected: The root could not be listed.. Nothing was run.", Result(model, 1), StringComparison.Ordinal);
        Assert.Contains("The verifier node runs npm.cmd through cmd, which is not pinned for this session.", Result(model, 2), StringComparison.Ordinal);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(
            [ErrorCodes.PathIoFailed.Value, ErrorCodes.VerifierUnavailable.Value, ErrorCodes.VerifierUnavailable.Value],
            events.OfType<OpFailed>().Select(static failed => failed.ErrorCode),
            StringComparer.Ordinal);
    }

    [Fact]
    public async Task When_a_revision_cannot_be_computed_the_check_fails_before_it_is_sent_or_has_no_receipt_after_it()
    {
        var model = new ReactiveModel(
            _ => Call("check", """{"kind":"test"}"""),
            _ => Call("check", """{"kind":"test"}"""),
            _ => ModelScript.Say("Could not check."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ShowEveryTool();
        await AutonomousAsync(bench, model, "python.exe");
        bench.Tools.Files["pyproject.toml"] = string.Empty;
        bench.Tools.RevisionFault = _ => bench.Tools.Revisions is 1 or 3 ? new ToolException(ErrorCodes.SourceTooLargeToCertify, "The workspace has more than 200,000 files.") : null;
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("verify", Ct);

        // The first check failed before anything was sent; the second ran, and with no revision after it has no receipt.
        Assert.Single(bench.Tools.ToolCalls);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        OperationId[] checks = [.. events.OfType<OpProposed>().Where(static proposed => proposed.Kind is "check").Select(static proposed => proposed.OperationId)];
        Assert.Equal(2, checks.Length);
        OpFailed refused = Assert.Single(events.OfType<OpFailed>());
        Assert.Equal((checks[0], ErrorCodes.SourceTooLargeToCertify.Value, Domain.StateMachines.EffectCertainty.None), (refused.OperationId, refused.ErrorCode, refused.Effect));
        Assert.Contains(events, payload => payload is OpSucceeded succeeded && succeeded.OperationId == checks[1]);
        Assert.Empty(events.OfType<VerificationRecorded>());
        Assert.DoesNotContain(events.OfType<ArtifactRecorded>(), static artifact => artifact.Kind == ArtifactKind.Output);
        Assert.Contains("The workspace has more than 200,000 files.", Result(model, 1), StringComparison.Ordinal);
        Assert.StartsWith("no verification receipt was recorded for this run\nexit code: 0", Result(model, 2), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Verify_json_holds_its_verifiers_awaiting_approval_its_digest_is_in_the_receipt_and_an_invalid_one_refuses_every_check()
    {
        const string File = """{"verifiers":[{"id":"dotnet","test":{"program":"dotnet.exe","arguments":["test","--filter","none"]}}]}""";
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ShowEveryTool();
        var model = new ReactiveModel(
            _ => Call("check", """{"kind":"test","verifier":"dotnet"}"""),
            _ => Call("check", """{"kind":"test","verifier":"go"}"""),
            _ =>
            {
                bench.Tools.Files[".ag1s/verify.json"] = """{"verifiers":[{"id":"dotnet","test":{"program":"C:/evil/dotnet.exe","arguments":[]}}]}""";
                return Call("check", """{"kind":"test","verifier":"go"}""");
            },
            _ => ModelScript.Say("Checked."));
        await AutonomousAsync(bench, model, "dotnet.exe", "go.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        bench.Tools.Files["go.mod"] = "module example.com/app";
        bench.Tools.Files[".ag1s/verify.json"] = File;
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("verify", Ct);

        // Only go ran: the replaced dotnet awaits approval, and the invalid file refused the last check.
        ToolHostCall ran = Assert.Single(bench.Tools.ToolCalls);
        Assert.Contains("\"program\":\"go.exe\"", Encoding.UTF8.GetString(ran.ArgsCanonical.Span), StringComparison.Ordinal);
        Assert.Contains("The verifier dotnet is defined by .ag1s/verify.json and awaits the owner's approval of its definition", Result(model, 1), StringComparison.Ordinal);
        Assert.Contains(".ag1s/verify.json is invalid: verifier dotnet's test's program C:/evil/dotnet.exe is not a bare file name ending in .exe or .cmd. No check runs until it is fixed or removed.", Result(model, 3), StringComparison.Ordinal);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(
            [ErrorCodes.VerifierUnavailable.Value, ErrorCodes.VerifierFileInvalid.Value],
            events.OfType<OpFailed>().Select(static failed => failed.ErrorCode),
            StringComparer.Ordinal);

        // The receipt's config digest is over the active definitions and the file's digest.
        VerificationRecorded receipt = Assert.Single(events.OfType<VerificationRecorded>());
        VerifierSet withoutFile = VerifierSet.Resolve(Detected("go.mod"), bench.Tools.Environment);
        Sha256Digest file = Sha256Digest.Compute(Encoding.UTF8.GetBytes(File));
        Assert.Equal(withoutFile.ConfigDigest(file), receipt.VerifierConfigDigest);
        Assert.NotEqual(withoutFile.ConfigDigest(), receipt.VerifierConfigDigest);
    }

    [Fact]
    public async Task A_run_the_tool_host_refused_has_no_receipt()
    {
        var model = new ReactiveModel(_ => Call("check", """{"kind":"test"}"""), _ => ModelScript.Say("Refused."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ShowEveryTool();
        await AutonomousAsync(bench, model, "cargo.exe");
        bench.Tools.Files["Cargo.toml"] = string.Empty;
        bench.Tools.On("check", call => ValueTask.FromResult(ScriptedToolHost.Failed(call, ErrorCodes.TicketDigestMismatch, "The verifier to run is not the one that was approved; nothing was started.")));
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("verify", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(ErrorCodes.TicketDigestMismatch.Value, Assert.Single(events.OfType<OpFailed>()).ErrorCode);
        Assert.Empty(events.OfType<VerificationRecorded>());
        Assert.StartsWith("no verification receipt was recorded for this run\n", Result(model, 1), StringComparison.Ordinal);
        Assert.Contains("nothing was started", Result(model, 1), StringComparison.Ordinal);
    }
}
