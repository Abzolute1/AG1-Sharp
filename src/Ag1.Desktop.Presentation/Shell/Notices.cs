using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Authority;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// What the desktop says outside its window (P6.4 contract 7; plan revision 93, design notes C37): a toast
/// when an approval waits and the window is not the one in front, or when a goal completes, needs the owner's review, stalls,
/// runs out of budget or is cancelled (row D-P8-87). Each is said once. Nothing is said about the session in view while the window is in front, and nothing ever
/// names a field, an argument, a path or anything the model wrote: a toast can show on the lock screen.
/// </summary>
public sealed class Notices
{
    private readonly Func<string, string?> _sessionName;
    private readonly HashSet<string> _said = new(StringComparer.Ordinal);

    /// <summary>Creates the rules; <paramref name="sessionName"/> gives a session's name in the sidebar, or null when it is not listed.</summary>
    public Notices(Func<string, string?> sessionName) => _sessionName = sessionName;

    /// <summary>Shows a notice; set by the window, which owns the toasts.</summary>
    public Action<Notice>? Show { get; set; }

    /// <summary>Whether notices are wanted at all (Settings, "Notifications").</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Whether the window is the one in front, as the window last said.</summary>
    public bool WindowInFront { get; set; }

    /// <summary>The session the window shows, or null.</summary>
    public string? InView { get; set; }

    /// <summary>Takes in one event from the Host and says what it calls for, once.</summary>
    public void OnEvent(Envelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (Of(envelope) is { } notice && Enabled && _said.Add(notice.Key) && !Watched(notice))
        {
            Show?.Invoke(notice);
        }
    }

    /// <summary>The notice an event calls for, or null; the rule alone, with nothing of who is looking.</summary>
    public Notice? Of(Envelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (string.Equals(envelope.Method, UiMethods.ApprovalRequested, StringComparison.Ordinal))
        {
            ApprovalRequestedBody asked = IpcBody.Decode<ApprovalRequestedBody>(envelope.Body);
            string? session = asked.SessionId is { } id ? TypedId.Format(id) : null;
            return new Notice("approval:" + TypedId.Format(asked.ApprovalId), session, Name(session), Asks(asked.Subject), IsApproval: true);
        }

        if (!string.Equals(envelope.Method, UiMethods.JournalEvent, StringComparison.Ordinal))
        {
            return null;
        }

        JournalEventBody stored = IpcBody.Decode<JournalEventBody>(envelope.Body);
        // Every way a goal ends or stops (row D-P8-87): done, waiting for a review, stalled, paused at its limit or by the owner (row
        // D-P8-115), or cancelled.
        string? text = stored.Type switch
        {
            EventTypes.GoalCompleted => "Goal completed.",
            EventTypes.GoalStalled when StallReasonOf(stored) is "BudgetExhausted" => "Goal paused at its limit; it waits for you.",
            EventTypes.GoalPaused => "Goal paused.",
            EventTypes.GoalStalled => "Goal stalled; it waits for you.",
            EventTypes.GoalReviewRequired => "Goal done; it needs your review.",
            EventTypes.GoalAbandoned => "Goal cancelled.",
            _ => null,
        };
        if (text is null || !StreamId.Parse(stored.Stream).TryGetSessionId(out SessionId sessionId))
        {
            return null;
        }

        string formatted = TypedId.Format(sessionId);
        return new Notice("event:" + stored.Seq.ToString(System.Globalization.CultureInfo.InvariantCulture), formatted, Name(formatted), text, IsApproval: false);
    }

    /// <summary>The reason a <c>goal.stalled</c> names, as the journal spells it; null when it names none.</summary>
    private static string? StallReasonOf(JournalEventBody stored) =>
        stored.Payload.ValueKind == System.Text.Json.JsonValueKind.Object && stored.Payload.TryGetProperty("reason", out System.Text.Json.JsonElement reason) && reason.ValueKind == System.Text.Json.JsonValueKind.String
            ? reason.GetString()
            : null;

    /// <summary>What a waiting question is, in the desktop's words, with nothing of the action itself.</summary>
    private static string Asks(string subject) => subject switch
    {
        ApprovalSubjects.Operation => "Needs your answer: the model asks to do something.",
        ApprovalSubjects.GoalReview => "Needs your answer: a goal's review.",
        _ => "Needs your answer: a change to the background service's settings.",
    };

    /// <summary>Whether the owner sees it already: the window in front and, for a goal, its session in view.</summary>
    private bool Watched(Notice notice) => WindowInFront && (notice.IsApproval || string.Equals(notice.SessionId, InView, StringComparison.Ordinal));

    private string Name(string? session) => session is null ? "AG1 Sharp" : _sessionName(session) ?? "A session";
}
