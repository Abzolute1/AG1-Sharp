using System.Text.Json;
using System.Xml.Linq;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Domain.Authority;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Testing;

namespace Ag1.Desktop.Tests.Shell;

/// <summary>
/// What the desktop says outside its window (P6.4 contract 7; plan revision 93, design notes C37): a waiting
/// approval when the window is not in front, and a goal completed, stalled or needing review unless its session is in view in
/// front; each once; nothing when switched off; never a field of the action. The tray's words, the preference that switches
/// notices off, and the manifest's per-monitor-v2 DPI.
/// </summary>
public sealed class NoticesTests
{
    private const string Secretish = "C:\\private\\deal-terms.txt";
    private static readonly SessionId Session = new(0x5e5);

    [Fact]
    public void A_waiting_approval_is_said_once_when_the_window_is_not_in_front_and_never_names_a_field()
    {
        var shown = new List<Notice>();
        var notices = new Notices(static _ => "Fix the build") { Show = shown.Add, WindowInFront = true };
        Envelope asked = Approval(1, Secretish);

        notices.OnEvent(asked);
        notices.WindowInFront = false;
        notices.OnEvent(Approval(2, Secretish));
        notices.OnEvent(Approval(2, Secretish));

        Notice notice = Assert.Single(shown);
        Assert.Equal(("Fix the build", "Needs your answer: the model asks to do something.", TypedId.Format(Session)), (notice.Title, notice.Text, notice.SessionId));
        Assert.DoesNotContain("deal-terms", notice.Title + notice.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(EventTypes.GoalCompleted, "Goal completed.")]
    [InlineData(EventTypes.GoalStalled, "Goal stalled; it waits for you.")]
    [InlineData(EventTypes.GoalReviewRequired, "Goal done; it needs your review.")]
    public void A_goal_that_ends_or_stalls_is_said_unless_its_session_is_in_view_in_front(string type, string text)
    {
        var shown = new List<Notice>();
        var notices = new Notices(static _ => null) { Show = shown.Add, WindowInFront = true, InView = TypedId.Format(Session) };

        notices.OnEvent(Goal(10, type));
        notices.InView = null;
        notices.OnEvent(Goal(11, type));
        notices.OnEvent(Goal(11, type));
        notices.Enabled = false;
        notices.OnEvent(Goal(12, type));

        Notice notice = Assert.Single(shown);
        Assert.Equal(("A session", text), (notice.Title, notice.Text));
    }

    [Fact]
    public void A_goal_paused_at_its_limit_a_paused_goal_and_a_cancelled_goal_are_each_said_in_their_own_words()
    {
        var notices = new Notices(static _ => null);

        // Row D-P8-115: a limit reached pauses the goal; it never "runs out".
        Assert.Equal("Goal paused at its limit; it waits for you.", notices.Of(Goal(30, EventTypes.GoalStalled, """{"goalId":"gol_1","reason":"BudgetExhausted"}"""))!.Text);
        Assert.Equal("Goal paused.", notices.Of(Goal(33, EventTypes.GoalPaused, """{"goalId":"gol_1"}"""))!.Text);
        Assert.Equal("Goal stalled; it waits for you.", notices.Of(Goal(31, EventTypes.GoalStalled, """{"goalId":"gol_1","reason":"NoProgress"}"""))!.Text);
        Assert.Equal("Goal cancelled.", notices.Of(Goal(32, EventTypes.GoalAbandoned))!.Text);
    }

    [Fact]
    public void Other_events_say_nothing_and_a_host_question_names_the_app()
    {
        var notices = new Notices(static _ => "named");

        Assert.Null(notices.Of(Goal(20, EventTypes.TurnStarted)));
        Assert.Null(notices.Of(new Envelope(EnvelopeKind.Event, 0, UiMethods.TurnText, IpcBody.Encode(new EmptyBody()))));
        Notice host = notices.Of(Approval(3, Secretish, subject: ApprovalSubjects.WorkspaceGrant, session: null))!;
        Assert.Equal(("AG1 Sharp", "Needs your answer: a change to the background service's settings.", (string?)null), (host.Title, host.Text, host.SessionId));
    }

    [Fact]
    public void The_tray_says_what_waits_and_what_runs_in_words()
    {
        SessionItem[] sessions =
        [
            Item("a", "needsApproval"), Item("b", "running"), Item("c", "running"), Item("d", "stalled"), Item("e", "idle"), Item("f", "running", state: "closed"),
        ];

        Assert.Equal("AG1 Sharp · 1 needs you · 2 running · 1 stalled", TrayWords.Of(sessions));
        Assert.Equal("AG1 Sharp · nothing running", TrayWords.Of([Item("e", "idle")]));
    }

    [Fact]
    public void Notifications_are_on_by_default_and_kept_when_turned_off()
    {
        string file = Path.Combine(Path.GetTempPath(), "ag1s-notices-" + Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(6)), "preferences.txt");
        try
        {
            DisplayPreferences first = DisplayPreferences.Load(file);
            Assert.True(first.Notifications);
            first.Notifications = false;

            Assert.False(DisplayPreferences.Load(file).Notifications);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(file)!, recursive: true);
        }
    }

    [Fact]
    public void The_app_declares_per_monitor_v2_DPI()
    {
        XDocument manifest = XDocument.Load(RepositoryPaths.Source("Ag1.Desktop", "app.manifest"));

        Assert.Contains(manifest.Descendants(), static element => string.Equals(element.Name.LocalName, "dpiAwareness", StringComparison.Ordinal) && string.Equals(element.Value.Trim(), "PerMonitorV2", StringComparison.Ordinal));
    }

    private static SessionItem Item(string id, string run, string state = "active") => new(id, "w", state, Tainted: false, Mode: null, run);

    private static Envelope Approval(int id, string path, string subject = ApprovalSubjects.Operation, SessionId? session = default)
    {
        var body = new ApprovalRequestedBody(
            new ApprovalId((UInt128)id), Sha256Digest.Compute("x"u8), "write", ToolEffect.Execute, [new ApprovalFieldBody("Path", path)], [AskReason.ModeRequiresApproval],
            DateTimeOffset.UnixEpoch, Tainted: false, subject, SessionId: string.Equals(subject, ApprovalSubjects.Operation, StringComparison.Ordinal) ? session ?? Session : null);
        return new Envelope(EnvelopeKind.Event, 0, UiMethods.ApprovalRequested, IpcBody.Encode(body));
    }

    private static Envelope Goal(long seq, string type, string payload = "{}") =>
        new(EnvelopeKind.Event, 0, UiMethods.JournalEvent, IpcBody.Encode(new JournalEventBody(seq, StreamId.ForSession(Session).Value, seq, type, 1, DateTimeOffset.UnixEpoch, JsonDocument.Parse(payload).RootElement)));
}
