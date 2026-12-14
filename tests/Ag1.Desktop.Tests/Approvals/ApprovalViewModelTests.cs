using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Approvals;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Testing;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Desktop.Tests.Approvals;

/// <summary>
/// The approval dialog's view model (design spec §7.10, P6.4 contract 4; plan revision 83, design notes
/// C28) with requests written here as test data: what it shows, when it lets Approve be pressed, and its countdown.
/// </summary>
public sealed class ApprovalViewModelTests
{
    [Fact]
    public void A_value_shows_every_character_with_control_and_format_characters_as_escapes_that_read_one_way()
    {
        static string C(int code) => ((char)code).ToString();
        string open = C(0x27E8), close = C(0x27E9), mark = C(0x21B5);
        string hostile = "rm -rf /" + C(0x1B) + "[2J" + C(9) + "next" + C(13) + C(10) + C(0x202E) + "evil" + C(0x200D) + C(0x2028)
            + open + "U+0041" + close + mark + " " + char.ConvertFromUtf32(0x1F600) + " " + C(0xD800) + "!";

        string shown = ApprovalText.Shown(hostile);

        string expected = "rm -rf /" + open + "ESC" + close + "[2J" + open + "TAB" + close + "next" + open + "CR" + close + mark + C(10)
            + open + "U+202E" + close + "evil" + open + "U+200D" + close + open + "U+2028" + close
            + open + "U+27E8" + close + "U+0041" + close + open + "U+21B5" + close + " " + char.ConvertFromUtf32(0x1F600) + " " + open + "U+D800" + close + "!";
        Assert.Equal(expected, shown);
        Assert.DoesNotContain(shown, static c => c != (char)10 && ApprovalText.IsUnsafe(c) && !char.IsSurrogate(c));
        Assert.Equal("plain", ApprovalText.Shown("plain"));
    }

    [Fact]
    public void A_field_is_read_only_when_every_part_of_it_has_been_inside_the_viewport()
    {
        var coverage = new ReadCoverage();
        coverage.Show(0, 100);
        coverage.Show(150, 300);
        Assert.True(coverage.Covers(10, 90));
        Assert.False(coverage.Covers(50, 200));

        coverage.Show(100.4, 160);
        Assert.True(coverage.Covers(50, 200));
        Assert.True(coverage.Covers(0, 300.5));
        Assert.False(coverage.Covers(0, 301));

        coverage.Show(400, 400);
        coverage.Show(double.NaN, 500);
        Assert.False(coverage.Covers(400, 401));
    }

    [Fact]
    public void Approve_waits_for_every_field_and_the_answer_carries_what_was_shown()
    {
        FakeTimeProvider time = TestClock.Create();
        var view = new ApprovalViewModel(Request(time, tier: ContainmentTier.Write), time);
        Assert.Equal((false, true, 2, "Allow write?"), (view.CanApprove, view.CanDeny, view.Unread, view.Heading));
        Assert.Contains("2 of 2 not yet read", view.ReadHint, StringComparison.Ordinal);

        view.Viewed(0, 100, [(0, 40), (60, 400)]);
        Assert.Equal((false, 1), (view.CanApprove, view.Unread));
        view.Viewed(250, 350, [(0, 40), (60, 400)]);
        Assert.False(view.CanApprove);
        view.Viewed(100, 260, [(0, 40), (60, 400)]);
        view.Viewed(340, 420, [(0, 40), (60, 400)]);

        Assert.Equal((true, 0, string.Empty), (view.CanApprove, view.Unread, view.ReadHint));
        Assert.Equal(12, view.DigestPrefix.Length);
        Assert.StartsWith("sha256:" + view.DigestPrefix, view.FullDigest, StringComparison.Ordinal);
        Assert.Equal("Runs contained, writing the workspace · asked because mode requires approval", view.Facts);
        Assert.Equal(("approval.field.1", "Path: notes.txt"), (view.Fields[1].Id, view.Fields[0].AccessibleName));
    }

    [Fact]
    public void The_countdown_announces_a_minute_and_ten_seconds_and_at_expiry_approve_is_disabled()
    {
        FakeTimeProvider time = TestClock.Create();
        var view = new ApprovalViewModel(Request(time, tier: ContainmentTier.Write, life: TimeSpan.FromSeconds(125)), time);
        view.Viewed(0, 1_000, [(0, 40), (60, 400)]);
        Assert.Equal(("2:05 left", string.Empty, true), (view.Countdown, view.Announcement, view.CanApprove));

        time.Advance(TimeSpan.FromSeconds(66));
        view.Tick();
        Assert.Equal(("0:59 left", "One minute left to answer."), (view.Countdown, view.Announcement));

        time.Advance(TimeSpan.FromSeconds(50));
        view.Tick();
        Assert.Equal(("0:09 left", "10 seconds left to answer."), (view.Countdown, view.Announcement));

        time.Advance(TimeSpan.FromSeconds(9));
        view.Tick();
        Assert.Equal((true, false, true), (view.IsExpired, view.CanApprove, view.CanDeny));
        Assert.Equal("This request has expired. No approval can be applied.", view.Countdown);
    }

    [Fact]
    public void A_tainted_request_names_its_sources_and_a_host_control_request_runs_outside_containment()
    {
        FakeTimeProvider time = TestClock.Create();
        var tainted = new ApprovalViewModel(Request(time, tier: ContainmentTier.WriteNet) with { Tainted = true, TaintSources = ["web:https://example.com", "file:outside" + ((char)0x202E).ToString()] }, time);
        var plain = new ApprovalViewModel(Request(time, tier: ContainmentTier.HostControl), time);
        var grant = new ApprovalViewModel(Request(time, tier: null) with { Subject = ApprovalSubjects.WorkspaceGrant }, time);

        Assert.Equal("This session took in content from outside the workspace, from web:https://example.com, file:outside" + ((char)0x27E8).ToString() + "U+202E" + ((char)0x27E9).ToString() + ". What it asks may come from that content.", tainted.TaintBanner);
        Assert.Equal((true, false, string.Empty), (tainted.IsTainted, plain.IsTainted, plain.TaintBanner));
        Assert.Equal((true, false), (plain.IsOutsideContainment, tainted.IsOutsideContainment));
        Assert.StartsWith("Runs outside containment", plain.Facts, StringComparison.Ordinal);
        Assert.Equal(("Grant a workspace?", "The background service itself"), (grant.Heading, grant.Facts.Split(" · ")[0]));
        Assert.Equal("This session took in content from outside the workspace. What it asks may come from that content.", new ApprovalViewModel(Request(time, ContainmentTier.Write) with { Tainted = true }, time).TaintBanner);
    }

    [Fact]
    public void A_request_the_host_closed_or_whose_connection_ended_can_no_longer_be_answered()
    {
        FakeTimeProvider time = TestClock.Create();
        var closed = new ApprovalViewModel(Request(time, ContainmentTier.Write), time);
        var lost = new ApprovalViewModel(Request(time, ContainmentTier.Write), time);
        closed.Viewed(0, 1_000, [(0, 40), (60, 400)]);

        closed.Closed("expired");
        lost.Lost();

        Assert.Equal((false, false, "The request expired before it was answered."), (closed.CanApprove, closed.CanDeny, closed.Outcome));
        Assert.Equal((false, "The connection to the background service ended. The background service denies a request whose last owner leaves."), (lost.CanDeny, lost.Outcome));
    }

    [Fact]
    public void Details_are_shown_apart_and_never_read_before_approve_and_the_countdown_shows_in_the_last_minute()
    {
        // C41: what the Host fixed is under Details; the answer reports only what had to be read.
        FakeTimeProvider time = TestClock.Create();
        ApprovalRequestedBody shell = Request(time, ContainmentTier.Write) with
        {
            Tool = "shell",
            Fields = [new("Command", "Get-ChildItem -Name"), new("Interpreter", "powershell.exe (sha256 00)", Detail: true), new("Working directory", "(workspace root)")],
        };
        var view = new ApprovalViewModel(shell, time);

        Assert.Equal(["Command", "Working directory"], view.Fields.Select(static field => field.Label), StringComparer.Ordinal);
        Assert.Equal(("Interpreter", "approval.field.1", true), (view.Details[0].Label, view.Details[0].Id, view.Details[0].IsShort));
        Assert.Equal(("approval.field.2", true), (view.Fields[1].Id, view.Fields[0].IsShort));
        Assert.False(view.ShowsCountdown);

        view.Viewed(0, 100, [(0, 20), (30, 50)]);

        Assert.True(view.CanApprove);
        Assert.Equal(2, shell.DisplayDigests().Count);
        Assert.False(new ApprovalFieldItem(0, "Diff", "+" + new string('a', ApprovalFieldItem.ShortLength)).IsShort);
        Assert.False(new ApprovalFieldItem(0, "Diff", "+a↵\n+b").IsShort);

        time.Advance(TimeSpan.FromMinutes(9));
        view.Tick();
        Assert.True(view.ShowsCountdown);
    }

    private static ApprovalRequestedBody Request(FakeTimeProvider time, ContainmentTier? tier, TimeSpan? life = null)
    {
        var ids = new SequentialIdSource();
        return new ApprovalRequestedBody(
            ApprovalId.New(ids),
            Sha256Digest.Compute("action"u8),
            "write",
            ToolEffect.WriteWorkspace,
            [new ApprovalFieldBody("Path", "notes.txt"), new ApprovalFieldBody("Diff", "+hello\n")],
            [AskReason.ModeRequiresApproval],
            time.GetUtcNow() + (life ?? TimeSpan.FromMinutes(10)),
            Tainted: false,
            Tier: tier);
    }
}
