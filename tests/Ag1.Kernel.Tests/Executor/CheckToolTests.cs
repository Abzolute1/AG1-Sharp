using System.Globalization;
using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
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
/// The <c>check</c> tool (design spec P4.4 contract 8; plan revisions 40 and 41, design notes
/// C1 to C6): the model names a verifier and a kind; the Kernel detects, resolves the program the Host pinned and binds
/// the command; the revision is taken before the run, once the check is authorized, and after it; the batch that settles
/// the check records its outcome, its output and its receipt, in that order; a check that cannot run is one read-only
/// refusal that runs nothing.
/// </summary>
public sealed class CheckToolTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_check_runs_the_pinned_verifier_with_the_bound_command_and_settles_its_output_and_receipt_after_its_outcome()
    {
        var model = new ReactiveModel(_ => Call("check", """{"kind":"test"}"""), _ => ModelScript.Say("Checked."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ShowEveryTool();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = "<Project />";
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("verify", Ct);

        // Detection is one contained read-only call; the check is sent the resolved invocation, bound by its command digest.
        ToolHostCall detect = Assert.Single(bench.Tools.Calls, static call => call.Tool is "detect");
        Assert.Equal((ContainmentTier.ReadOnly, "{}"), (detect.Tier, Encoding.UTF8.GetString(detect.ArgsCanonical.Span)));
        ToolHostCall check = Assert.Single(bench.Tools.ToolCalls);
        Assert.Equal(("check", ContainmentTier.Write), (check.Tool, check.Tier));
        Assert.Equal("""{"arguments":["build","--nologo","-v","q","-m:1","-p:Ag1RunTestApplications=true"],"kind":"test","program":"dotnet.exe","verifier":"dotnet"}""", Encoding.UTF8.GetString(check.ArgsCanonical.Span));
        CommandBinding binding = new VerifierInvocation("dotnet", "test", "dotnet.exe", ["build", "--nologo", "-v", "q", "-m:1", "-p:Ag1RunTestApplications=true"], null).Binding(Pin("dotnet.exe"), null, 300_000);
        Assert.Equal("\"C:/toolchains/dotnet.exe\" \"build\" \"--nologo\" \"-v\" \"q\" \"-m:1\" \"-p:Ag1RunTestApplications=true\"", binding.CommandLine);
        Assert.Equal(binding.Digest, check.CommandDigest);
        Assert.Equal(300_000, check.TimeoutMs);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(["verify.detect", "check"], events.OfType<OpProposed>().Select(static proposed => proposed.Kind), StringComparer.Ordinal);
        OperationId operation = events.OfType<OpProposed>().Last().OperationId;
        int settled = Index(events, payload => payload is OpSucceeded succeeded && succeeded.OperationId == operation);
        var output = (ArtifactRecorded)events[settled + 1];
        var receipt = (VerificationRecorded)events[settled + 2];
        byte[] printed = "Passed!\n"u8.ToArray();
        Assert.Equal(new ArtifactRecorded(output.ArtifactId, ArtifactKind.Output, Sha256Digest.Compute(printed), printed.Length, "check", operation, Selector: "output"), output);

        Sha256Digest revision = (await bench.Tools.GetWorkspaceRevisionAsync(session.SessionId, default, WorkspaceRevisionMode.Content, Ct)).Revision;
        VerifierSet set = VerifierSet.Resolve(Detected("App.csproj"), bench.Tools.Environment);
        Assert.Equal(
            new VerificationRecorded(receipt.ReceiptId, operation, "dotnet.test", VerifierKind.Test, set.ConfigDigest(), Sha256Digest.Compute("[\"dotnet.exe\",\"build\",\"--nologo\",\"-v\",\"q\",\"-m:1\",\"-p:Ag1RunTestApplications=true\"]"u8), 0, VerificationStatus.Passed, revision, revision, output.ArtifactId, Baseline: false, []),
            receipt);

        // The model's result is the receipt, the status first.
        string result = Result(model, 1);
        Assert.StartsWith(
            $"receipt {receipt.ReceiptId}: Passed; dotnet.test, exit code 0; source revision before {revision}, after {revision}; output {output.ArtifactId}\nexit code: 0\n",
            result,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_status_follows_how_the_run_ended_and_a_build_has_no_no_tests_rule()
    {
        var outcomes = new Queue<Func<ScriptedCall, ValueTask<ToolHostResult>>>(
        [
            call => ScriptedToolHost.RunAsync(call, "error CS1002: ; expected\n", exitCode: 1),
            call => ScriptedToolHost.RunAsync(call, "No test is available in App.Tests.dll\n", exitCode: 0),
            call => ScriptedToolHost.RunAsync(call, "still running\n", exitCode: null, timedOut: true),
            call => ScriptedToolHost.RunAsync(call, "much\n", exitCode: null, outputLimit: true),
            call => ScriptedToolHost.RunAsync(call, "No test is available\n", exitCode: 0),
            call => ScriptedToolHost.RunAsync(call, string.Empty, exitCode: 0),
        ]);
        var model = new ReactiveModel(
            _ => Call("check", """{"kind":"build"}"""),
            _ => Call("check", """{"kind":"test","verifier":"dotnet"}"""),
            _ => Call("check", """{"kind":"test","timeoutMs":1000}"""),
            _ => Call("check", """{"kind":"test"}"""),
            _ => Call("check", """{"kind":"build"}"""),
            _ => Call("check", """{"kind":"test"}"""),
            _ => ModelScript.Say("Checked."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ShowEveryTool();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.sln"] = string.Empty;
        bench.Tools.On("check", call => outcomes.Dequeue()(call));
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("verify", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(
            [
                (VerifierKind.Build, VerificationStatus.Failed, 1),
                (VerifierKind.Test, VerificationStatus.NoTests, 0),
                (VerifierKind.Test, VerificationStatus.TimedOut, -1),
                (VerifierKind.Test, VerificationStatus.Inconclusive, -1),
                (VerifierKind.Build, VerificationStatus.Passed, 0),
                (VerifierKind.Test, VerificationStatus.Passed, 0),
            ],
            events.OfType<VerificationRecorded>().Select(static receipt => (receipt.Kind, receipt.Status, receipt.ExitCode)));

        // A run stopped at a limit fails, and its receipt still follows its outcome; the call's own time limit is bound.
        Assert.Equal(1_000, bench.Tools.ToolCalls[2].TimeoutMs);
        OperationId timedOut = events.OfType<VerificationRecorded>().ElementAt(2).OperationId;
        int failed = Index(events, payload => payload is OpFailed failure && failure.OperationId == timedOut);
        Assert.Equal(ErrorCodes.ToolTimedOut.Value, ((OpFailed)events[failed]).ErrorCode);
        Assert.IsType<ArtifactRecorded>(events[failed + 1]);
        Assert.IsType<VerificationRecorded>(events[failed + 2]);

        // A run that printed nothing has an empty output artifact.
        ArtifactRecorded empty = events.OfType<ArtifactRecorded>().Last();
        Assert.Equal((Sha256Digest.Compute([]), 0L), (empty.Sha256, empty.Bytes));
        Assert.StartsWith("receipt vrf_", Result(model, 3), StringComparison.Ordinal);
        Assert.Contains(": TimedOut; dotnet.test, exit code -1;", Result(model, 3), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_command_script_runs_through_the_pinned_cmd_with_the_whole_command_line_bound()
    {
        var model = new ReactiveModel(_ => Call("check", """{"kind":"build"}"""), _ => ModelScript.Say("Built."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ShowEveryTool();
        await AutonomousAsync(bench, model, "npm.cmd");
        bench.Tools.Environment = bench.Tools.Environment with { Interpreters = [.. bench.Tools.Environment.Interpreters, ScriptedToolHost.Pinned("cmd", "C:/Windows/System32/cmd.exe")] };
        bench.Tools.Files["package.json"] = """{"scripts":{"build":"tsc","typecheck":"tsc --noEmit"}}""";
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("build", Ct);

        ToolHostCall check = Assert.Single(bench.Tools.ToolCalls);
        CommandBinding binding = new VerifierInvocation("node", "build", "npm.cmd", ["run", "typecheck", "--silent"], null)
            .Binding(Pin("npm.cmd"), ScriptedToolHost.Pinned("cmd", "C:/Windows/System32/cmd.exe"), 300_000);
        Assert.Equal("\"C:/Windows/System32/cmd.exe\" /d /s /c \"\"C:/toolchains/npm.cmd\" \"run\" \"typecheck\" \"--silent\"\"", binding.CommandLine);
        Assert.Equal(binding.Digest, check.CommandDigest);
        Assert.Equal(VerificationStatus.Passed, Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<VerificationRecorded>()).Status);
    }

    [Fact]
    public async Task The_approver_sees_what_runs_and_the_revision_before_is_taken_once_the_check_is_approved()
    {
        var model = new ReactiveModel(_ => Call("check", """{"kind":"test","timeoutMs":60000}"""), _ => ModelScript.Say("Checked."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ShowEveryTool();
        Configure(bench, model, "go.exe");
        bench.Tools.Files["go.mod"] = "module example.com/app";
        bench.Presenter.Approve(_ =>
        {
            // The workspace changes while the approval waits: the run starts from what is there once it is approved.
            bench.Tools.Files["main.go"] = "package main";
            return Task.CompletedTask;
        });
        bench.Tools.On("check", async call =>
        {
            ToolHostResult ran = await ScriptedToolHost.RunAsync(call, "ok  \texample.com/app\t0.01s\n", exitCode: 0);
            bench.Tools.Files["main_test.go"] = "package main";
            return ran;
        });
        SessionActor session = await bench.StartSessionAsync();
        Sha256Digest asked = (await bench.Tools.GetWorkspaceRevisionAsync(session.SessionId, default, WorkspaceRevisionMode.Content, Ct)).Revision;

        await session.PromptAsync("verify", Ct);

        Assert.Equal(
            [
                ("Verifier", "go"),
                ("Kind", "test"),
                ("Program", $"C:/toolchains/go.exe (sha256 {Hex(Pin("go.exe").Sha256)})"),
                ("Interpreter", $"C:/toolchains/go.exe (sha256 {Hex(Pin("go.exe").Sha256)})"),
                ("Command line", "\"C:/toolchains/go.exe\" \"test\" \"./...\""),
                ("Working directory", "(workspace root)"),
                ("Time limit", "60000 ms"),
                ("Leases released", "(none)"),
            ],
            Assert.Single(bench.Presenter.Shown).Fields.Select(static field => (field.Label, field.Value)));
        VerificationRecorded receipt = Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<VerificationRecorded>());
        bench.Tools.Files.Remove("main_test.go");
        Sha256Digest approved = (await bench.Tools.GetWorkspaceRevisionAsync(session.SessionId, default, WorkspaceRevisionMode.Content, Ct)).Revision;
        bench.Tools.Files["main_test.go"] = "package main";
        Sha256Digest ran = (await bench.Tools.GetWorkspaceRevisionAsync(session.SessionId, default, WorkspaceRevisionMode.Content, Ct)).Revision;
        Assert.NotEqual(asked, approved);
        Assert.Equal((approved, ran), (receipt.SourceRevisionBefore, receipt.SourceRevisionAfter));
        Assert.Equal(VerificationStatus.Passed, receipt.Status);
    }

    [Fact]
    public async Task Output_that_is_not_the_output_the_receipt_describes_is_not_retained_and_inconclusive()
    {
        var model = new ReactiveModel(
            _ => Call("check", """{"kind":"test"}"""),
            _ => Call("check", """{"kind":"test"}"""),
            _ => ModelScript.Say("Checked."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ShowEveryTool();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        int run = 0;
        bench.Tools.On("check", async call =>
        {
            // The stream is the output the run sent; the receipt's own size or digest of it is another.
            ToolHostResult sent = await ScriptedToolHost.RunAsync(call, "Passed!\n", exitCode: 0);
            ToolReceipt receipt = ToolReceiptCodec.Decode(sent.Receipt.Span);
            string data = receipt.Data.GetRawText();
            string other = run++ == 0
                ? data.Replace("\"outputBytes\":8", "\"outputBytes\":9", StringComparison.Ordinal)
                : data.Replace(Convert.ToHexStringLower(Sha256Digest.Compute("Passed!\n"u8).ToArray()), Convert.ToHexStringLower(Sha256Digest.Compute("other"u8).ToArray()), StringComparison.Ordinal);
            Assert.NotEqual(data, other, StringComparer.Ordinal);
            using var document = System.Text.Json.JsonDocument.Parse(other);
            return ScriptedToolHost.Result(ToolStatus.Succeeded, receipt with { Data = document.RootElement.Clone() }, exitCode: 0);
        });
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("verify", Ct);

        Assert.Equal(
            [VerificationStatus.Inconclusive, VerificationStatus.Inconclusive],
            (await bench.EventsAsync(session.SessionId)).OfType<VerificationRecorded>().Select(static receipt => receipt.Status));
    }

    [Fact]
    public async Task A_check_releases_the_leases_it_cites_in_its_receipt_each_once()
    {
        string leased = string.Empty;
        var model = new ReactiveModel(
            _ => Call("read", """{"path":"notes.txt"}"""),
            _ => Call("artifact", """{"op":"list"}"""),
            requests => Call("artifact", $$"""{"op":"lease","id":"{{leased = ReactiveModel.Ids(requests[^1], "art")[0]}}"}"""),
            _ => Call("check", $$"""{"kind":"test","release":["{{leased}}","{{leased}}"]}"""),
            _ => Call("artifact", """{"op":"list"}"""),
            _ => ModelScript.Say("Checked."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ShowEveryTool();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["App.csproj"] = string.Empty;
        bench.Tools.Files["notes.txt"] = string.Join('\n', Enumerable.Range(1, 400).Select(static n => string.Create(CultureInfo.InvariantCulture, $"line {n} of the notes")));
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("verify", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        ArtifactId artifact = ArtifactId.Parse(leased);
        VerificationRecorded receipt = Assert.Single(events.OfType<VerificationRecorded>());
        Assert.Equal([artifact], receipt.ReleasedLeases);
        Assert.Empty(events.OfType<LeaseReleased>());
        Assert.Contains($"; released {artifact}\n", Result(model, 4), StringComparison.Ordinal);

        // The list after the check shows the artifact without a lease.
        Assert.DoesNotContain("leasedUntil", Result(model, 5), StringComparison.Ordinal);
        Assert.Contains(leased, Result(model, 5), StringComparison.Ordinal);
    }
}
