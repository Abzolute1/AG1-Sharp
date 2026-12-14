using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Approvals;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Testing;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Desktop.Tests.Approvals;

/// <summary>
/// The approval card (the owner's decisions of 2026-12-13: "default is ALWAYS small, even between sessions"): every card opens small under
/// "Approval cards: Small" and whole under Full, and nothing remembers it was opened; the opened card shows the thing asked about whole, the
/// outside-rights line and the outside-content warning when they hold, and every field to read; what was under Details is there too,
/// nothing twice; the answers and keys are as they were; and every kind of question the view model knows comes out with a title, a reason,
/// its details and its small line (<see cref="ApprovalSmallCardTests"/>). The requests are test data.
/// </summary>
public sealed class ApprovalCardTests
{
    internal const string RunsAs = "You, outside the sandbox: it can read and change anything your account can, and reach the network.";
    internal const string Why = "The sandbox stopped it: it runs npm, which the sandbox cannot find but your own PATH has.";

    [Fact]
    public void A_card_opens_small_even_when_the_one_before_was_opened_and_whole_when_the_owner_chose_full()
    {
        FakeTimeProvider time = TestClock.Create();
        var desk = new ApprovalDesk(new InlineUi(), time);
        var ids = new SequentialIdSource();
        ApprovalRequestedBody first = FullRights(time, "npm install", ids) with { Small = true };
        ApprovalRequestedBody second = FullRights(time, "npm test", ids) with { Small = true };
        desk.OnEvent(Requested(first));
        desk.OnEvent(Requested(second));

        var opened = new ApprovalCard(desk.Current!);
        Assert.False(opened.IsOpen);
        opened.IsOpen = true;
        desk.OnEvent(new Envelope(EnvelopeKind.Event, 0, UiMethods.ApprovalClosed, IpcBody.Encode(new ApprovalClosedBody(first.ApprovalId, "cancelled"))));

        Assert.Equal("npm test", desk.Current!.Fields[new ApprovalCard(desk.Current).Hero].Text);
        Assert.False(new ApprovalCard(desk.Current).IsOpen);

        // The same request drawn again is a new card, small too: nothing remembers that it was opened.
        Assert.False(new ApprovalCard(opened.View).IsOpen);

        // Under "Approval cards: Full" the card opens whole by itself, so the owner is never stuck at a card they cannot approve.
        Assert.True(new ApprovalCard(new ApprovalViewModel(FullRights(time, "npm ci"), time)).IsOpen);
    }

    [Fact]
    public void Details_holds_every_field_of_todays_card_and_nothing_is_said_twice()
    {
        FakeTimeProvider time = TestClock.Create();
        var view = new ApprovalViewModel(FullRights(time, "npm install --save-dev vitest") with { Tainted = true, TaintSources = ["web:https://example.com", "web:https://docs.example.org"] }, time);
        var card = new ApprovalCard(view);
        IReadOnlyList<string> closed = card.ClosedWords;
        string details = string.Join("\n", card.DetailLines.Select(static line => line.Label + " " + line.Value));

        foreach (ApprovalFieldBody field in view.Request.Fields)
        {
            string value = ApprovalText.Shown(field.Value);
            string said = ApprovalCard.FactValue(field.Label, value);
            int inClosed = closed.Count(words => words.Contains(said, StringComparison.Ordinal));
            int inDetails = card.DetailLines.Count(line => string.Equals(line.Value, value, StringComparison.Ordinal));
            Assert.True(inClosed + inDetails == 1, $"{field.Label} is shown {inClosed} times closed and {inDetails} times under Details.");
            Assert.Equal(field.Detail == true, inDetails == 1);
        }

        Assert.Equal(["Interpreter", "Command line", "Why you're asked", "Outside content", "Covers", "Digest"], card.DetailLines.Select(static line => line.Label), StringComparer.Ordinal);
        Assert.Contains(view.Sentence, details, StringComparison.Ordinal);
        Assert.Contains("web:https://example.com, web:https://docs.example.org", details, StringComparison.Ordinal);
        Assert.Contains("Covers this exact command, once", details, StringComparison.Ordinal);
        Assert.Equal(view.DigestPrefix, card.DetailLines[^1].Value);
        Assert.DoesNotContain(closed, words => words.Contains("Covers", StringComparison.Ordinal) || words.Contains(view.DigestPrefix, StringComparison.Ordinal));
    }

    [Fact]
    public void A_long_command_is_whole_and_the_rights_and_warning_lines_are_in_the_closed_card()
    {
        FakeTimeProvider time = TestClock.Create();
        string command = string.Join(" ; ", Enumerable.Range(1, 40).Select(static at => $"npm install package-{at}@latest --save-dev")) + "\nnpm run build -- --verbose";
        var view = new ApprovalViewModel(FullRights(time, command) with { Tainted = true, TaintSources = [.. Enumerable.Range(1, 7).Select(static at => $"web:https://site{at}.example")] }, time);
        var card = new ApprovalCard(view);

        Assert.Equal("Run this outside the sandbox?", card.Title);
        Assert.Equal(ApprovalText.Shown(command), view.Fields[card.Hero].Text);
        Assert.Contains(ApprovalText.Shown(command), card.ClosedWords, StringComparer.Ordinal);
        Assert.DoesNotContain(card.ClosedWords, static words => words.Contains('…', StringComparison.Ordinal) || words.Contains("...", StringComparison.Ordinal));
        Assert.Equal(Why, card.Reason);
        Assert.Contains("Runs as " + RunsAs, card.ClosedWords, StringComparer.Ordinal);
        Assert.Equal("This session read 7 websites. The command may come from one of them.", card.Warning);
        Assert.Contains(card.Warning, card.ClosedWords, StringComparer.Ordinal);
        Assert.Equal("Shell powershell", card.Facts[0].Label + " " + card.Facts[0].Text);
        Assert.Contains("Time limit 2 min", card.ClosedWords, StringComparer.Ordinal);
        Assert.True(card.FactsInline);

        // Outside containment with no "Runs as" of the Host's: the line of why says it; with one of the Host's reasons, the app's line does.
        var outside = new ApprovalCard(new ApprovalViewModel(Shell(time, "git push") with { Tier = ContainmentTier.HostControl, Reasons = [AskReason.HostControl] }, time));
        Assert.StartsWith("Runs outside containment, with every right of your Windows account.", outside.Reason, StringComparison.Ordinal);
        Assert.Equal((string.Empty, string.Empty), (outside.Rights, outside.Warning));
        var github = new ApprovalCard(new ApprovalViewModel(Shell(time, "gh pr merge 7") with { Tier = ContainmentTier.HostControl, Reasons = [AskReason.GitHubAskFirst], Fields = [new("Why", "Merging is set to ask first."), new("Command", "gh pr merge 7")] }, time));
        Assert.Equal(("Merging is set to ask first.", ApprovalCard.OutsideWords), (github.Reason, github.Rights));
        Assert.Contains(ApprovalCard.OutsideWords, github.ClosedWords, StringComparer.Ordinal);

        // Contained and untainted: neither line.
        var inside = new ApprovalCard(new ApprovalViewModel(Shell(time, "dotnet build"), time));
        Assert.Equal((string.Empty, string.Empty, "Run this command?"), (inside.Rights, inside.Warning, inside.Title));
        Assert.Equal("This session took in outside content. The command may come from it.", new ApprovalCard(new ApprovalViewModel(Shell(time, "dotnet build") with { Tainted = true }, time)).Warning);
    }

    [Fact]
    public void The_answers_keys_and_digest_are_unchanged()
    {
        FakeTimeProvider time = TestClock.Create();
        ApprovalRequestedBody request = FullRights(time, "npm install");
        var view = new ApprovalViewModel(request, time);

        Assert.Equal(("Run once", "Allow for this session", "Don't run"), ApprovalWords.Answers(request));
        Assert.Equal(("Approve", string.Empty, "Deny"), ApprovalWords.Answers(Shell(time, "dotnet build")));
        Assert.Equal(SheetKey.Deny, SheetKeys.Decide("Escape", alt: false, control: false, canApprove: true));
        Assert.Equal(SheetKey.Swallow, SheetKeys.Decide("Enter", alt: false, control: false, canApprove: true));
        Assert.Equal(SheetKey.Swallow, SheetKeys.Decide("A", alt: true, control: false, canApprove: false));
        Assert.Equal(SheetKey.Open, SheetKeys.Decide("D", alt: true, control: false, canApprove: false));
        Assert.Equal(SheetKey.None, SheetKeys.Decide("D", alt: false, control: false, canApprove: true));

        // Under "Approval cards: Full" Approve waits until every field to read was shown, and reports each of them.
        Assert.False(view.CanApprove);
        view.Viewed(0, 1_000, [.. view.Fields.Select(static (_, at) => ((double)at * 20, (double)at * 20 + 10))]);
        Assert.Equal(SheetKey.Approve, SheetKeys.Decide("A", alt: true, control: false, view.CanApprove));
        Assert.Equal(ApprovalField.Reported(request.Fields.Select(static field => new ApprovalField(field.Label, field.Value, field.Detail == true))), request.DisplayDigests());
        Assert.Equal(6, request.DisplayDigests().Count);
        Assert.Equal(request.DisplayDigests(), view.Shown());
    }

    [Theory]
    [InlineData("120000 ms", "2 min")]
    [InlineData("90000 ms", "1 min 30 s")]
    [InlineData("120500 ms", "2 min 0.5 s")]
    [InlineData("30000 ms", "30 s")]
    [InlineData("1250 ms", "1.25 s")]
    [InlineData("5400000 ms", "1 h 30 min")]
    [InlineData("3600001 ms", "1 h 0.001 s")]
    [InlineData("999 ms", "999 ms")]
    [InlineData("24 hours, then it is stopped", "24 hours, then it is stopped")]
    public void A_time_limit_is_said_in_its_largest_exact_units_and_never_rounded(string given, string said)
    {
        Assert.Equal(said, ApprovalCard.FactValue("Time limit", given));
        Assert.Equal(given, ApprovalCard.FactValue("Shell", given));
    }

    public static TheoryData<string> Kinds => [.. Questions(TestClock.Create()).Keys];

    /// <summary>The 29 kinds of question, each with the title of its opened card and the line of its small card.</summary>
    internal static Dictionary<string, (ApprovalRequestedBody Request, string Title, string Line)> Questions(FakeTimeProvider time) =>
        Titled(time).ToDictionary(static pair => pair.Key, static pair => (pair.Value.Request, pair.Value.Title, Lines[pair.Key]), StringComparer.Ordinal);

    private static readonly Dictionary<string, string> Lines = new(StringComparer.Ordinal)
    {
        ["shell"] = "Run a command in the sandbox",
        ["full rights"] = "Run npm outside the sandbox",
        ["job outside"] = "Start a job outside the sandbox",
        ["write"] = "Write NOTES.md",
        ["protected file"] = "Change the protected file .git/config",
        ["fetch"] = "Fetch a page from example.com",
        ["search"] = "Search the web",
        ["memory about you"] = "Remember something about you",
        ["memory archive"] = "Change what is kept about you",
        ["folder memory"] = "Change what this folder remembers",
        ["plan"] = "Accept a plan",
        ["preview"] = "Let the preview load from cdn.example.com",
        ["download"] = "Download a picture from example.com",
        ["mcp tool"] = "Use the connected tool github.create_issue",
        ["workspace grant"] = "Grant a workspace",
        ["workspace revoke"] = "Revoke a workspace",
        ["toolchain grant"] = "Let the sandbox use a toolchain",
        ["toolchain revoke"] = "Revoke a toolchain",
        ["policy"] = "Change the policy",
        ["secret set"] = "Store a key",
        ["secret delete"] = "Remove a key",
        ["uninstall"] = "Undo what AG1 Sharp set up on this PC",
        ["session mode"] = "Change the session's mode",
        ["goal review"] = "Confirm your review of the goal",
        ["goal resume"] = "Resume the goal",
        ["budget"] = "Review the goal's unresolved usage",
        ["verifier"] = "Activate a verifier",
        ["undo"] = "Undo a change",
        ["mcp register"] = "Add a connected tool server",
    };

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Each_kind_of_question_maps_to_a_title_a_reason_and_its_details(string kind)
    {
        FakeTimeProvider time = TestClock.Create();
        (ApprovalRequestedBody request, string title, _) = Questions(time)[kind];
        var card = new ApprovalCard(new ApprovalViewModel(request, time));

        Assert.Equal(title, card.Title);
        Assert.EndsWith(".", card.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("!", card.Title + card.Reason + card.Warning, StringComparison.Ordinal);
        Assert.DoesNotContain("please", card.Title + card.Reason + card.Warning, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(["Covers", "Digest"], card.DetailLines.TakeLast(2).Select(static line => line.Label), StringComparer.Ordinal);
        foreach (ApprovalFieldBody field in request.Fields)
        {
            string value = ApprovalText.Shown(field.Value);
            string said = ApprovalCard.FactValue(field.Label, value);
            bool closed = card.ClosedWords.Any(words => words.Contains(said, StringComparison.Ordinal));
            bool details = card.DetailLines.Any(line => string.Equals(line.Value, value, StringComparison.Ordinal));
            Assert.True(field.Detail == true ? details && !closed : closed && !details, $"{kind}: {field.Label} is not where it belongs.");
        }
    }

    private static Dictionary<string, (ApprovalRequestedBody Request, string Title)> Titled(FakeTimeProvider time)
    {
        ApprovalRequestedBody shell = Shell(time, "dotnet build");
        ApprovalRequestedBody host = shell with { Tool = "host", Effect = ToolEffect.HostControl, Tier = null, Reasons = [AskReason.HostControl], Fields = [new("Directory", @"D:\code\app"), new("Identity", "volume serial 1", Detail: true)] };
        return new(StringComparer.Ordinal)
        {
            ["shell"] = (shell, "Run this command?"),
            ["full rights"] = (FullRights(time, "npm install"), "Run this outside the sandbox?"),
            ["job outside"] = (shell with { Tool = "job", Tier = ContainmentTier.HostControl, Reasons = [AskReason.HostControl] }, "Start this job outside the sandbox?"),
            ["write"] = (shell with { Tool = "write", Effect = ToolEffect.WriteWorkspace, Fields = [new("Path", "NOTES.md"), new("Expected state", "absent"), new("Diff", "+hello\n")] }, "Write this file?"),
            ["protected file"] = (shell with { Tool = "edit", Effect = ToolEffect.WriteWorkspace, Reasons = [AskReason.ProtectedPath], Fields = [new("Path", ".git/config"), new("Diff", "-a\n+b\n")] }, "Change a protected file?"),
            ["fetch"] = (shell with { Tool = "web_fetch", Effect = ToolEffect.Network, Tier = ContainmentTier.WriteNet, Reasons = [AskReason.TaintedEgress], Fields = [new("Page", "https://example.com/?q=1")] }, "Fetch this page?"),
            ["search"] = (shell with { Tool = "web_search", Effect = ToolEffect.Network, Tier = ContainmentTier.WriteNet, Reasons = [AskReason.TaintedEgress], Fields = [new("Search", "a long query")] }, "Search the web?"),
            ["memory about you"] = (shell with { Tool = "memory", Effect = ToolEffect.StateOnly, Tier = null, Reasons = [AskReason.UserDurableState], Fields = [new(ApprovalCard.MemoryLabel, "Answer briefly."), new("op", "add"), new("scope", "user")] }, "Remember this about you?"),
            ["memory archive"] = (shell with { Tool = "memory", Effect = ToolEffect.StateOnly, Tier = null, Reasons = [AskReason.UserDurableState], Fields = [new("op", "archive"), new("scope", "user"), new("id", "mem_1")] }, "Change what is kept about you?"),
            ["folder memory"] = (shell with { Tool = "memory", Effect = ToolEffect.StateOnly, Tier = null, Reasons = [AskReason.TaintedDurableState], Fields = [new("op", "add"), new("scope", "workspace"), new("text", "Tests use xUnit.")] }, "Change what this folder remembers?"),
            ["plan"] = (shell with { Tool = "submit_plan", Effect = ToolEffect.StateOnly, Reasons = [AskReason.PlanAcceptance], Fields = [new("Plan", "Tidy the notes"), new("Step 1", "Sort them.")] }, "Accept this plan?"),
            ["preview"] = (shell with { Tool = "preview", Effect = ToolEffect.Network, Tier = null, Reasons = [AskReason.NewNetworkOrigin], Fields = [new("Site", "https://cdn.example.com")] }, "Let the preview load from this site?"),
            ["download"] = (shell with { Tool = "web_download", Effect = ToolEffect.Network, Tier = ContainmentTier.WriteNet, Reasons = [AskReason.NetworkTier], Fields = [new("Image URL", "https://example.com/a.png"), new("Workspace path", "a.png"), new("Expected state", "absent")] }, "Download this picture?"),
            ["mcp tool"] = (shell with { Tool = "github.create_issue", Effect = ToolEffect.Network, Tier = null, Reasons = [AskReason.McpTool, AskReason.ExternalWrite], Fields = [new("title", "Bug"), new("body", "It breaks.\nOften.")] }, "Allow github.create_issue?"),
            ["workspace grant"] = (host with { Subject = ApprovalSubjects.WorkspaceGrant }, "Grant a workspace?"),
            ["workspace revoke"] = (host with { Subject = ApprovalSubjects.WorkspaceRevoke }, "Revoke a workspace?"),
            ["toolchain grant"] = (host with { Subject = ApprovalSubjects.ToolchainGrant }, "Let the sandbox use a toolchain?"),
            ["toolchain revoke"] = (host with { Subject = ApprovalSubjects.ToolchainRevoke }, "Revoke a toolchain?"),
            ["policy"] = (host with { Subject = ApprovalSubjects.PolicySet, Fields = [new("Rule added", "shell: command starts with dotnet"), new("Revision", "from 3 to 4")] }, "Change the policy?"),
            ["secret set"] = (host with { Subject = ApprovalSubjects.SecretSet, Fields = [new("Secret", "provider/anthropic"), new("Fingerprint", "ab12; the value itself is never shown")] }, "Store a key?"),
            ["secret delete"] = (host with { Subject = ApprovalSubjects.SecretDelete, Fields = [new("Secret", "provider/anthropic")] }, "Remove a key?"),
            ["uninstall"] = (host with { Subject = ApprovalSubjects.HostUninstall, Fields = [new("Workspaces", "None is granted."), new("Afterwards", "The Host stops.")] }, "Undo what AG1 Sharp set up on this PC?"),
            ["session mode"] = (host with { Subject = ApprovalSubjects.SessionMode, Fields = [new("Mode", "Full access for this session only"), new("Session", "ses_1", Detail: true)] }, "Change the session's mode?"),
            ["goal review"] = (host with { Subject = ApprovalSubjects.GoalReview, Fields = [new("Review", "an independent review")] }, "Confirm your review of the goal?"),
            ["goal resume"] = (host with { Subject = ApprovalSubjects.GoalResume, Fields = [new("New limits", "2 hours")] }, "Resume the goal?"),
            ["budget"] = (host with { Subject = ApprovalSubjects.BudgetResolve }, "Review the goal's unresolved usage?"),
            ["verifier"] = (host with { Subject = ApprovalSubjects.VerifierActivate }, "Activate a verifier?"),
            ["undo"] = (host with { Subject = ApprovalSubjects.Undo }, "Undo a change?"),
            ["mcp register"] = (host with { Subject = ApprovalSubjects.McpRegister, Tool = "mcp.register" }, "Allow mcp.register?"),
        };
    }

    internal static Envelope Requested(ApprovalRequestedBody body) => new(EnvelopeKind.Event, 0, UiMethods.ApprovalRequested, IpcBody.Encode(body));

    internal static ApprovalRequestedBody FullRights(FakeTimeProvider time, string command, SequentialIdSource? ids = null) => Shell(time, command, ids) with
    {
        Tier = ContainmentTier.HostControl,
        Reasons = [AskReason.FullRights],
        Fields =
        [
            new("Runs as", RunsAs),
            new("Why", Why),
            new("Command", command),
            new("Shell", "powershell"),
            new("Interpreter", @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe (sha256 00ff)", Detail: true),
            new("Command line", "powershell.exe -NoProfile -Command " + command, Detail: true),
            new("Working directory", "(workspace root)"),
            new("Time limit", "120000 ms"),
        ],
    };

    internal static ApprovalRequestedBody Shell(FakeTimeProvider time, string command, SequentialIdSource? ids = null) => new(
        ApprovalId.New(ids ?? new SequentialIdSource()),
        Sha256Digest.Compute(System.Text.Encoding.UTF8.GetBytes(command)),
        "shell",
        ToolEffect.Execute,
        [new ApprovalFieldBody("Command", command), new ApprovalFieldBody("Interpreter", "powershell.exe", Detail: true)],
        [AskReason.ModeRequiresApproval],
        time.GetUtcNow() + TimeSpan.FromMinutes(10),
        Tainted: false,
        Tier: ContainmentTier.Write);
}
