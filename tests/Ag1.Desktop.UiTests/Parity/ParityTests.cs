using System.Runtime.InteropServices;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Desktop.UiTests.Support;
using Ag1.Host.Tests.Support;
using Ag1.Testing;
using Ag1.Testing.Manifest;
using Ag1.Testing.Models;
using Windows.Win32.UI.Accessibility;

namespace Ag1.Desktop.UiTests.Parity;

/// <summary>
/// AC-6.04 (plan revision 96, design notes C40): a scenario driven through the desktop, its questions answered
/// in the approval dialog through UI Automation, writes the journal the CLI writes for it, event for event by type and payload
/// digest. Both runs are against Hosts given the same identifiers, wall clock and boundary key (<see cref="HostPins"/>), with the
/// workspace at the same path; only the fields Windows assigns are left out (<see cref="ParityJournal.WindowsFacts"/>).
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class ParityTests
{
    private const string MilestonePrompt = "Summarise this repository in NOTES.md.";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_P3_milestone_driven_through_the_desktop_writes_the_journal_the_CLI_writes()
    {
        string root = TestManifest.CreateFolder("ag1s-parity-");
        try
        {
            string inputs = Directory.CreateDirectory(Path.Combine(root, "inputs")).FullName;
            string transcript = ResponsesOnly(RepositoryPaths.Fixture("transcripts", "p3-first-turn.jsonl"), Path.Combine(inputs, "first-turn.jsonl"));
            string approvals = Path.Combine(inputs, "approve.txt");
            await File.WriteAllTextAsync(approvals, "approve\napprove\n", Ct);
            string workspace = Path.Combine(root, "workspace");

            // Both runs' Hosts show this instant; an approval lives 600 s from it, longer than the two runs take.
            DateTimeOffset at = new(TimeProvider.System.GetUtcNow().UtcTicks / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond, TimeSpan.Zero);
            void Sample(string folder) => CopyFixture(RepositoryPaths.Fixture("workspaces", "p3-sample"), folder);

            ParityJournal cli = await RunAsync(at, workspace, Sample, async (host, _) =>
            {
                (int exit, string output) = await CliRun.RunAsync(host.Options.PipeName, ["run", "--workspace", workspace, "--prompt", MilestonePrompt, "--transcript", transcript, "--approve-script", approvals], Ct);
                Assert.True(exit == 0, output);
            });
            ParityJournal desktop = await RunAsync(at, workspace, Sample, async (host, granted) =>
            {
                TestClient owner = await host.OwnerClientAsync();
                SessionInfoBody session = await owner.CallAsync<SessionCreateBody, SessionInfoBody>(UiMethods.SessionCreate, new SessionCreateBody(granted.WorkspaceId, await File.ReadAllTextAsync(transcript, Ct), null));
                await DriveAsync(host, session, MilestonePrompt, planFirst: false, "Done.");
                await owner.CallAsync<SessionRefBody, EmptyBody>(UiMethods.SessionClose, new SessionRefBody(session.SessionId));
            });

            IReadOnlyList<string> differences = cli.DifferencesFrom(desktop);
            Assert.True(differences.Count == 0, string.Join("\n", differences.Take(10)));
            Assert.Contains(Ag1.Contracts.Events.EventTypes.ApprovalConsumed, cli.Types, StringComparer.Ordinal);
        }
        finally
        {
            TestManifest.DeleteFolder(root);
        }
    }

    [Fact]
    public async Task Scenario_S1_driven_through_the_desktop_writes_the_journal_the_CLI_writes()
    {
        // A plan-first goal on the real Host: the write while planned is denied, the plan approved, the fix written, both checks pass
        // in the containers, and the goal completes on their receipts. The owner is asked for the verifier's activation, the plan,
        // the write and each check.
        string root = TestManifest.CreateFolder("ag1s-parity-");
        try
        {
            string inputs = Directory.CreateDirectory(Path.Combine(root, "inputs")).FullName;
            string approvals = Path.Combine(inputs, "approve.txt");
            await File.WriteAllTextAsync(approvals, string.Concat(Enumerable.Repeat("approve\n", 8)), Ct);
            string workspace = Path.Combine(root, "workspace");
            string toolchain = Path.Combine(root, "toolchain");
            DateTimeOffset at = new(TimeProvider.System.GetUtcNow().UtcTicks / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond, TimeSpan.Zero);

            // One toolchain for every run: a pinned program is bound to its file's identity, which Windows assigns to each copy.
            _ = Directory.CreateDirectory(toolchain);
            File.Copy(Path.Combine(Environment.SystemDirectory, "HOSTNAME.EXE"), Path.Combine(toolchain, "check.exe"));
            static void Calc(string folder) => S1Workspace(folder);

            // The completion cites the checks' receipts. The run is the same up to them each time, so a rehearsal finds their ids.
            string rehearsal = Path.Combine(inputs, "s1-rehearsal.jsonl");
            await File.WriteAllTextAsync(rehearsal, S1Transcript([]), Ct);
            ParityJournal rehearsed = await RunAsync(at, workspace, Calc, async (host, granted) =>
            {
                await host.GrantToolchainAsync(granted.WorkspaceId, toolchain);
                _ = await CliRun.RunAsync(host.Options.PipeName, S1Arguments(workspace, rehearsal, approvals), Ct);
            });
            IReadOnlyList<string> receipts = rehearsed.ReceiptIds();
            Assert.Equal(2, receipts.Count);
            string transcript = Path.Combine(inputs, "s1.jsonl");
            await File.WriteAllTextAsync(transcript, S1Transcript(receipts), Ct);

            ParityJournal cli = await RunAsync(at, workspace, Calc, async (host, granted) =>
            {
                await host.GrantToolchainAsync(granted.WorkspaceId, toolchain);
                (int exit, string output) = await CliRun.RunAsync(host.Options.PipeName, S1Arguments(workspace, transcript, approvals), Ct);
                Assert.True(exit == 0, output);
            });
            ParityJournal desktop = await RunAsync(at, workspace, Calc, async (host, granted) =>
            {
                await host.GrantToolchainAsync(granted.WorkspaceId, toolchain);
                TestClient owner = await host.OwnerClientAsync();
                SessionInfoBody session = await owner.CallAsync<SessionCreateBody, SessionInfoBody>(UiMethods.SessionCreate, new SessionCreateBody(granted.WorkspaceId, await File.ReadAllTextAsync(transcript, Ct), null));
                await DriveAsync(host, session, S1Objective, planFirst: true, S1End);
                await owner.CallAsync<SessionRefBody, EmptyBody>(UiMethods.SessionClose, new SessionRefBody(session.SessionId));
            });

            IReadOnlyList<string> differences = cli.DifferencesFrom(desktop);
            Assert.True(differences.Count == 0, string.Join("\n", differences.Take(10)));
            Assert.Contains(Ag1.Contracts.Events.EventTypes.GoalCompleted, cli.Types, StringComparer.Ordinal);
        }
        finally
        {
            TestManifest.DeleteFolder(root);
        }
    }

    /// <summary>
    /// One run: the workspace made afresh at <paramref name="workspace"/> by <paramref name="populate"/>, a pinned Host, the workspace
    /// granted as a test's setup grants it (no question: its digest would bind the folder's identity, which Windows assigns),
    /// <paramref name="drive"/>, and the journal read before the Host and the workspace are gone.
    /// </summary>
    private static async Task<ParityJournal> RunAsync(DateTimeOffset at, string workspace, Action<string> populate, Func<DesktopHost, Ag1.Domain.Containment.WorkspaceGrant, Task> drive)
    {
        // A grant records the exact traversal path through the Host data folder too.
        // Recreate it empty under this scenario's registered root for every run.
        string data = Path.Combine(Path.GetDirectoryName(workspace)!, "host");
        Assert.False(Directory.Exists(data));
        populate(Directory.CreateDirectory(workspace).FullName);
        try
        {
            HostPins pins = HostPins.Fresh(at) with { DataDirectory = data };
            await using DesktopHost host = await DesktopHost.StartAsync(pins, Ct);
            // Identical prerequisites on both sides, including every associated journal event.
            await host.FullApprovalsAsync();
            await host.SetModeAsync("locked-down");
            // Offline transcripts need a selection but no key. A saved secret would
            // carry a different, correctly salted fingerprint on each fresh install.
            TestClient owner = await host.OwnerClientAsync();
            ModelListBody models = await owner.CallAsync<ModelAddBody, ModelListBody>(UiMethods.ModelAdd,
                new ModelAddBody("parity", ModelProtocols.OpenAiCompat, new Uri("http://127.0.0.1:9"), "parity", 100_000, 8_000, ModelNetworks.Local, MakeDefault: true));
            Assert.Equal("parity", models.InUse);
            Ag1.Domain.Containment.WorkspaceGrant granted = await host.GrantDirectoryAsync(workspace);
            await drive(host, granted);
            return await ParityJournal.ReadAsync(host.Options.JournalDirectory, Ct);
        }
        finally
        {
            Directory.Delete(workspace, recursive: true);
            if (Directory.Exists(data))
            {
                Directory.Delete(data, recursive: true);
            }
        }
    }

    /// <summary>
    /// The desktop's part: a seen window, the owner, the session opened, <paramref name="prompt"/> sent (with Plan chosen when
    /// <paramref name="planFirst"/>), and every question approved in the dialog, read through first, until the model says <paramref name="end"/>.
    /// </summary>
    private static async Task DriveAsync(DesktopHost host, SessionInfoBody session, string prompt, bool planFirst, string end)
    {
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, unseen: false, Ct);
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.AutomationId, "shell.host-status", StringComparison.Ordinal) && element.Name.EndsWith(", owner", StringComparison.Ordinal)), "the owner role", Ct);
        (await app.ElementAsync("sidebar.session." + Ag1.Domain.Ids.TypedId.Format(session.SessionId), Ct)).Select();
        if (planFirst)
        {
            // Plan, chosen under the input, makes the next message start a plan-first goal (C33).
            (await app.ElementAsync("composer.access", Ct)).Invoke();
            (await app.ElementAsync("composer.access." + Presentation.Pages.AccessLevel.PlanKey, Ct)).Invoke();
        }

        Type(await app.ElementAsync("composer.input", Ct), prompt);
        (await app.ElementAsync("composer.send", Ct)).Invoke();
        while (true)
        {
            IReadOnlyList<Element> shown = await app.UntilAsync(
                visible => visible.Any(static element => element.AutomationId is "approval.approve" or "composer.plan.review") || visible.Any(element => string.Equals(element.Name, end, StringComparison.Ordinal)),
                "a question, a plan waiting for review, or the model's last words",
                Ct);
            if (!shown.Any(static element => string.Equals(element.AutomationId, "approval.approve", StringComparison.Ordinal)))
            {
                // v11, stage D: a plan waits in the strip on the composer until it is opened for review in the approval sheet.
                if (shown.FirstOrDefault(static element => string.Equals(element.AutomationId, "composer.plan.review", StringComparison.Ordinal)) is { } review)
                {
                    review.Invoke();
                    continue;
                }

                return;
            }

            await ApproveAsync(app);
        }
    }

    /// <summary>Reads the request through, as a person scrolls, and approves it once the dialog lets them.</summary>
    private static async Task ApproveAsync(DesktopApp app)
    {
        // Windows keeps the foreground for the window a person last used; the dialog counts what is shown in front.
        app.Window.SetFocus();
        var request = (IUIAutomationScrollPattern)(await app.ElementAsync("approval.request", Ct)).Native.GetCurrentPattern(UIA_PATTERN_ID.UIA_ScrollPatternId);
        // As a person scrolls: each step moves at most nine tenths of the viewport, so no strip is passed over. A step is a share of
        // the scroll range; the viewport, as a share of the whole request, says how much of the range one step may cover.
        while (request.CurrentVerticallyScrollable != 0 && request.CurrentVerticalScrollPercent < 99.5)
        {
            double view = request.CurrentVerticalViewSize;
            double step = view >= 100 ? 100 : 0.9 * 100 * view / (100 - view);
            double wanted = Math.Min(100, request.CurrentVerticalScrollPercent + step);
            request.SetScrollPercent(-1, wanted);
            _ = await app.Uia.UntilAsync(() => request.CurrentVerticalScrollPercent >= wanted - 0.5 ? app.Window : null, TimeSpan.FromSeconds(30), "the request scrolled to " + wanted + " % (at " + request.CurrentVerticalScrollPercent + " %, view " + request.CurrentVerticalViewSize + " %)", Ct);
        }

        Element approve;
        try
        {
            approve = await app.Uia.UntilAsync(() => Element.Find(app.Uia, app.Window, "approval.approve") is { Enabled: true } enabled ? enabled : null, TimeSpan.FromSeconds(30), "Approve enabled", Ct);
        }
        catch (TimeoutException stayed)
        {
            string hint = Element.Find(app.Uia, app.Window, "approval.read-hint")?.Name ?? "(no hint)";
            string fields = string.Join(" | ", (await app.UntilAsync(static _ => true, "the dialog", Ct)).Where(static element => element.AutomationId.StartsWith("approval.", StringComparison.Ordinal)).Select(static element => element.AutomationId + "=" + element.Name));
            throw new InvalidOperationException($"Approve stayed disabled; scrollable {request.CurrentVerticallyScrollable}, at {request.CurrentVerticalScrollPercent} %; hint: {hint}; {fields}", stayed);
        }

        approve.Invoke();
        // The next request can already have a new Approve button before UI Automation
        // reports the old sheet leaving. Never mistake a new request for the one we read.
        _ = await app.Uia.UntilAsync(() => Gone(app, approve) ? app.Window : null, TimeSpan.FromSeconds(30), "the approved dialog closed", Ct);
    }

    private static bool Gone(DesktopApp app, Element original)
    {
        try
        {
            return Element.Find(app.Uia, app.Window, "approval.approve") is not { } current
                || !app.Uia.Automation.CompareElements(original.Native, current.Native);
        }
        catch (COMException gone) when (gone.HResult == unchecked((int)0x80040201))
        {
            return true;
        }
    }

    private const string S1Objective = "Make Calc.Add add, so that the tests pass";
    private const string S1End = "Done: Add adds, and the tests pass.";
    private const string OriginalCalc = "namespace App;\n\npublic static class Calc\n{\n    public static int Add(int a, int b) => a - b;\n}\n";
    private const string FixedCalc = "namespace App;\n\npublic static class Calc\n{\n    public static int Add(int a, int b) => a + b;\n}\n";

    private static string[] S1Arguments(string workspace, string transcript, string approvals) =>
        ["run", "--workspace", workspace, "--goal", S1Objective, "--plan-first", "--transcript", transcript, "--approve-script", approvals];

    /// <summary>S1's workspace: <c>src/Calc.cs</c> with its bug and a verifier whose build and test are a harmless program that exits 0.</summary>
    private static void S1Workspace(string folder)
    {
        _ = Directory.CreateDirectory(Path.Combine(folder, "src"));
        File.WriteAllText(Path.Combine(folder, "src", "Calc.cs"), OriginalCalc);
        _ = Directory.CreateDirectory(Path.Combine(folder, ".ag1s"));
        File.WriteAllText(Path.Combine(folder, ".ag1s", "verify.json"), """{"verifiers":[{"id":"calc","build":{"program":"check.exe","arguments":[]},"test":{"program":"check.exe","arguments":[]}}]}""");
    }

    /// <summary>S1's model, as the Kernel's scenario has it, its completion citing <paramref name="receipts"/>.</summary>
    private static string S1Transcript(IReadOnlyList<string> receipts)
    {
        string expected = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(OriginalCalc)));
        string fix = new System.Text.Json.Nodes.JsonObject { ["path"] = "src/Calc.cs", ["content"] = FixedCalc, ["expectedSha256"] = expected }.ToJsonString();
        string evidence = string.Join(',', receipts.Select(static id => "\"" + id + "\""));
        return DesktopHost.Script(
            ModelScript.Call(("c1", "write", """{"path":"plan.md","content":"planned","expectedSha256":"absent"}""")),
            ModelScript.Call(("draft", "submit_plan", """{"op":"add","items":[{"text":"Fix Calc.Add and test the change","produces":["src/Calc.cs"],"verifier":"calc.test"}]}""")),
            ModelScript.Call(("c2", "submit_plan", """{"op":"submit","title":"Make Add add"}""")),
            ModelScript.Call(("c3", "write", fix)),
            ModelScript.Call(("c4", "check", """{"kind":"build","verifier":"calc"}""")),
            ModelScript.Call(("c5", "check", """{"kind":"test","verifier":"calc"}""")),
            ModelScript.Call(("done", "todo", """{"op":"update","match_text":"S1: Fix Calc.Add and test the change","status":"done"}""")),
            ModelScript.Call(("c6", "complete", "{\"summary\":\"All tests pass.\",\"evidence\":[" + evidence + "]}")),
            ModelScript.Say(S1End));
    }

    /// <summary>The responses of a committed transcript, without the request digests it was written against (another folder, other digests).</summary>
    private static string ResponsesOnly(string committed, string written)
    {
        Transcript parsed = Transcript.Parse(File.ReadAllText(committed));
        File.WriteAllText(written, new Transcript(parsed.Seed, [.. parsed.Entries.Select(static entry => entry with { ExpectRequestDigest = null })]).Format());
        return written;
    }

    private static void CopyFixture(string source, string target)
    {
        foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            string copy = Path.Combine(target, Path.GetRelativePath(source, file));
            _ = Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }
    }

    private static unsafe void Type(Element box, string text)
    {
        nint value = Marshal.StringToBSTR(text);
        try
        {
            ((IUIAutomationValuePattern)box.Native.GetCurrentPattern(UIA_PATTERN_ID.UIA_ValuePatternId)).SetValue(new Windows.Win32.Foundation.BSTR((char*)value));
        }
        finally
        {
            Marshal.FreeBSTR(value);
        }
    }
}
