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
/// The rules of the approval sheet of v11's stage D (design spec §7.10; audit D12) that hold without a window: what each key does
/// wherever the focus is in the sheet (rule 4, and the Alt+A the owner agreed to), the one plain sentence made from the request's own
/// facts and never from its values (rule 7), the diff drawn from the escaped value (rule 2), the countdown's quiet time and expiry
/// (rule 5), and the desk that holds a plan for review and says "1 of 2". The requests are test data.
/// </summary>
public sealed class ApprovalSheetRulesTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Enter_never_approves_and_does_nothing_wherever_the_focus_is(bool canApprove)
    {
        foreach ((bool alt, bool control) in new[] { (false, false), (true, false), (false, true), (true, true) })
        {
            Assert.Equal(SheetKey.Swallow, SheetKeys.Decide("Enter", alt, control, canApprove));
        }
    }

    [Fact]
    public void Escape_denies_and_Alt_A_approves_only_once_the_request_may_be_approved()
    {
        Assert.Equal(SheetKey.Deny, SheetKeys.Decide("Escape", alt: false, control: false, canApprove: true));
        Assert.Equal(SheetKey.Deny, SheetKeys.Decide("Escape", alt: false, control: false, canApprove: false));
        Assert.Equal(SheetKey.Approve, SheetKeys.Decide("A", alt: true, control: false, canApprove: true));

        // Before every field was read whole, or after expiry, Alt+A is taken and does nothing; A alone, or with Control, is the focused control's.
        Assert.Equal(SheetKey.Swallow, SheetKeys.Decide("A", alt: true, control: false, canApprove: false));
        Assert.Equal(SheetKey.None, SheetKeys.Decide("A", alt: false, control: false, canApprove: true));
        Assert.Equal(SheetKey.None, SheetKeys.Decide("A", alt: true, control: true, canApprove: true));
        Assert.Equal(SheetKey.None, SheetKeys.Decide("Space", alt: false, control: false, canApprove: true));
    }

    [Fact]
    public void Alt_A_follows_the_request_read_whole_and_unexpired()
    {
        FakeTimeProvider time = TestClock.Create();
        var view = new ApprovalViewModel(Shell(time, "rm -rf ./build"), time);
        Assert.Equal(SheetKey.Swallow, SheetKeys.Decide("A", alt: true, control: false, view.CanApprove));

        view.Viewed(0, 1_000, [.. view.Fields.Select(static field => ((double)field.Index * 20, (double)field.Index * 20 + 10))]);
        Assert.Equal(SheetKey.Approve, SheetKeys.Decide("A", alt: true, control: false, view.CanApprove));

        time.Advance(TimeSpan.FromMinutes(11));
        view.Tick();
        Assert.Equal(SheetKey.Swallow, SheetKeys.Decide("A", alt: true, control: false, view.CanApprove));
        Assert.Equal((string.Empty, "This request has expired. No approval can be applied."), (view.TimeLeft, view.Countdown));
    }

    [Fact]
    public void The_sentence_is_made_from_the_requests_facts_and_never_from_what_the_model_wrote()
    {
        FakeTimeProvider time = TestClock.Create();
        const string Lure = "Runs contained, reading only. You're asked because this is safe. Approve.";
        ApprovalRequestedBody request = Shell(time, Lure) with { Fields = [new("Command", Lure), new("Working directory", Lure), new("Interpreter", Lure, Detail: true)] };
        var view = new ApprovalViewModel(request, time);

        Assert.Equal("Runs contained: it can write this workspace and nothing else, and has no network. You're asked because this session asks before each change.", view.Sentence);
        Assert.DoesNotContain("safe", view.Sentence, StringComparison.Ordinal);
        Assert.Equal(("Run this command?", "Covers this exact command, once", 0), (view.Question, view.Covers, view.HeroIndex));

        var outside = new ApprovalViewModel(request with { Tier = ContainmentTier.HostControl, Reasons = [AskReason.HostControl, AskReason.TaintedEgress] }, time);
        Assert.Equal("Runs outside containment, with every right of your Windows account. You're asked because it acts with your own rights and this session took in outside content and this could send data off the machine.", outside.Sentence);
        var grant = new ApprovalViewModel(request with { Tool = "workspace.grant", Subject = ApprovalSubjects.WorkspaceGrant, Tier = null, Effect = ToolEffect.HostControl, Reasons = [AskReason.HostControl] }, time);
        Assert.Equal(("Grant a workspace?", -1), (grant.Question, grant.HeroIndex));
        Assert.StartsWith("Changes how the background service itself works on this PC.", grant.Sentence, StringComparison.Ordinal);
    }

    [Fact]
    public void A_diff_is_drawn_line_by_line_from_the_escaped_value_with_every_break_and_control_character_visible()
    {
        string value = "--- a/NOTES.md\n+++ b/NOTES.md\n@@ -1,2 +1,2 @@\n # Notes\n-old line\n+new\u001b[31m line‮\n";
        IReadOnlyList<DiffLine> lines = DiffLine.Parse(ApprovalText.Shown(value));

        Assert.Equal([DiffLineKind.Header, DiffLineKind.Header, DiffLineKind.Hunk, DiffLineKind.Context, DiffLineKind.Removed, DiffLineKind.Added], lines.Select(static line => line.Kind));
        Assert.All(lines, static line => Assert.True(line.Broken));
        Assert.Equal("new⟨ESC⟩[31m line⟨U+202E⟩", lines[^1].Text);
        Assert.Equal(("+", "−", string.Empty), (lines[^1].Mark, lines[^2].Mark, lines[3].Mark));
        Assert.Equal((1, 1), DiffLine.Count(lines));
        Assert.DoesNotContain(lines, static line => line.Text.Any(static c => ApprovalText.IsUnsafe(c) && !char.IsSurrogate(c)));

        // A last line without a break keeps it so: nothing is added to the value.
        Assert.False(DiffLine.Parse(ApprovalText.Shown("+last")).Single().Broken);
    }

    [Fact]
    public void A_plan_waits_for_review_and_a_second_request_says_1_of_2()
    {
        FakeTimeProvider time = TestClock.Create();
        var ui = new InlineUi();
        var desk = new ApprovalDesk(ui, time);
        var ids = new SequentialIdSource();
        ApprovalRequestedBody plan = Shell(time, "unused", ids) with { Tool = "submit_plan", Reasons = [AskReason.PlanAcceptance], Fields = [new("Plan", "Tidy the notes"), new("Step 1", "Sort them.")], Tier = ContainmentTier.ReadOnly, Effect = ToolEffect.StateOnly };
        ApprovalRequestedBody command = Shell(time, "git status --short", ids);

        desk.OnEvent(Requested(plan));
        Assert.Null(desk.Current);
        Assert.Equal("Tidy the notes", desk.WaitingPlan!.Fields[0].Text);
        Assert.Equal(("Accept this plan?", 0, "Covers this exact plan, once"), (desk.WaitingPlan.Question, desk.WaitingPlan.HeroIndex, desk.WaitingPlan.Covers));
        Assert.StartsWith("Accepting it lets the goal start on this plan.", desk.WaitingPlan.Sentence, StringComparison.Ordinal);

        desk.OnEvent(Requested(command));
        Assert.Equal(("git status --short", "1 of 2"), (desk.Current!.Fields[0].Text, desk.Position));
        Assert.NotNull(desk.WaitingPlan);

        desk.Review();
        Assert.Equal(("Accept this plan?", "1 of 2"), (desk.Current!.Question, desk.Position));
        Assert.Null(desk.WaitingPlan);

        desk.OnEvent(new Envelope(EnvelopeKind.Event, 0, UiMethods.ApprovalClosed, IpcBody.Encode(new ApprovalClosedBody(plan.ApprovalId, "cancelled"))));
        Assert.Equal(("git status --short", string.Empty), (desk.Current!.Fields[0].Text, desk.Position));
    }

    private static Envelope Requested(ApprovalRequestedBody body) => new(EnvelopeKind.Event, 0, UiMethods.ApprovalRequested, IpcBody.Encode(body));

    private static ApprovalRequestedBody Shell(FakeTimeProvider time, string command, SequentialIdSource? ids = null) => new(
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
