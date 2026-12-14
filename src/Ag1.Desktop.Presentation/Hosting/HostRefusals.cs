using System.Text.RegularExpressions;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;

namespace Ag1.Desktop.Presentation.Hosting;

/// <summary>
/// What a person reads when the background service refuses something a session asked (the owner's dead end of 2026-12-03: "Session
/// ses_01a23be3… is Suspended; it takes no prompt until it is resumed."). Every refusal becomes plain words with what to do: the
/// codes the desktop can meet on a message, a plan, a stop, a continue, an attachment or a read of the conversation each have one
/// sentence of their own; any other is a calm sentence of the caller's, then the service's own words with the internal ones taken
/// out. Nothing shown names a session id, an error code or the service's names for a session's states; the code stays on the
/// exception for whoever logs it.
/// </summary>
public static partial class HostRefusals
{
    /// <summary>Said when the connection ended rather than the service refusing.</summary>
    public const string Unreachable = "The background service stopped answering. It is being reconnected.";

    private const string DiskWords = "AG1 Sharp could not save to its history on disk. Check that the disk has free space, then try again.";
    private const string DefectWords = "Something went wrong in the background service and nothing changed. Try again; if it keeps happening, restart AG1 Sharp.";

    /// <summary>The sentence of each code that has one sentence whatever its words.</summary>
    private static readonly Dictionary<string, string> Table = new(StringComparer.Ordinal)
    {
        [ErrorCodes.TurnInProgress.Value] = "This session is still answering an earlier message. Wait for it to finish, or stop it, then send again.",
        [ErrorCodes.GoalInProgress.Value] = "This session is already working on a goal. Let it finish, or stop it, before starting another.",
        [ErrorCodes.GoalStalled.Value] = "This session's goal is paused and waits for you. Resume it in the goal's panel, or cancel it, then send again.",
        [ErrorCodes.GoalBudgetExhausted.Value] = "This session's goal reached a limit of its budget. Add more, or continue without limit, in the goal's panel.",
        [ErrorCodes.UnknownKindOrMethod.Value] = "The background service on this PC is older than this window and cannot do this yet. Restart AG1 Sharp to update it.",
        [ErrorCodes.TooManyRequests.Value] = "The background service is busy. Try again in a moment.",
        [ErrorCodes.JournalReadOnly.Value] = "AG1 Sharp found damage in its saved history and keeps it read-only, so nothing new can be saved. The notice at the top of the window says how to repair it.",
        [ErrorCodes.JournalStorageFailure.Value] = DiskWords,
        [ErrorCodes.JournalUnreadable.Value] = DiskWords,
        [ErrorCodes.ContainmentNoRoomForNewSandbox.Value] = "Windows has no room for another protected workspace until you sign out or restart. Restart Windows, then try again.",
        [ErrorCodes.ContainmentResourcesExhausted.Value] = "Windows is short of resources to run this session's tools. Close some programs, then try again.",
        [ErrorCodes.GrantNotFound.Value] = "This session's folder is no longer shared with AG1 Sharp. Add the folder again, then start a new session in it.",
        [ErrorCodes.WorkspaceIdentityMismatch.Value] = "This session's folder was moved or replaced. Add it again, then start a new session in it.",
        [ErrorCodes.ProviderUnavailable.Value] = "No model is ready for this session. Choose one under the message box, or set one up in Settings.",
        [ErrorCodes.ApprovalExpired.Value] = "This question waited too long and expired, so the step did not run. Ask again in the session.",
        [ErrorCodes.HelloRequired.Value] = "This approval needs Windows Hello. Approve it again and confirm with Windows Hello.",
        [ErrorCodes.IllegalTransition.Value] = DefectWords,
        [ErrorCodes.Unspecified.Value] = DefectWords,
    };

    /// <summary>
    /// The sentence for <paramref name="refused"/>: its own when its code has one, else <paramref name="unmapped"/>, a calm sentence
    /// of the caller's ("Your message was not sent."), followed by the service's words with ids, codes and state names taken out.
    /// </summary>
    public static string Words(HostCallException refused, string unmapped)
    {
        ArgumentNullException.ThrowIfNull(refused);
        return Words(refused.Code, refused.Message, unmapped);
    }

    /// <summary>The sentence for a refusal with <paramref name="code"/> and <paramref name="message"/>; see <see cref="Words(HostCallException, string)"/>.</summary>
    public static string Words(string? code, string? message, string unmapped)
    {
        ArgumentNullException.ThrowIfNull(unmapped);
        if (string.IsNullOrEmpty(code))
        {
            return Unreachable;
        }

        if (Mapped(code, message ?? string.Empty) is { } own)
        {
            return own;
        }

        string said = Scrub(message);
        string first = Sentence(unmapped);
        return said.Length == 0 ? first : first + " " + said;
    }

    /// <summary>
    /// The service's words fit to show: error codes and ids removed, "Session ses_…" said as "This session", the service's state names
    /// (Suspended, Active, Closed) in plain words, and "Host" as "background service"; one sentence or more, ending in a full stop.
    /// </summary>
    public static string Scrub(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return string.Empty;
        }

        string text = CodePattern().Replace(message, string.Empty);
        text = SessionIdPattern().Replace(text, static found => char.IsUpper(found.Value[0]) ? "This session" : "this session");
        text = IdPattern().Replace(text, string.Empty);
        text = StatePattern().Replace(text, static found => found.Value switch
        {
            "Suspended" => "paused",
            "Active" => "open",
            _ => "closed",
        });
        text = HostPattern().Replace(text, "background service");
        text = SpacePattern().Replace(text, " ").Replace(" .", ".", StringComparison.Ordinal).Replace(" ,", ",", StringComparison.Ordinal).Replace(" ;", ";", StringComparison.Ordinal).Replace(" :", ":", StringComparison.Ordinal).Trim(' ', ':', ';', ',');
        return text.Length == 0 ? string.Empty : Sentence(char.ToUpperInvariant(text[0]) + text[1..]);
    }

    /// <summary>The sentence of a code that has one, chosen by its words where one code has several meanings; null for any other.</summary>
    private static string? Mapped(string code, string message)
    {
        if (string.Equals(code, ErrorCodes.SessionNotActive.Value, StringComparison.Ordinal))
        {
            return Has(message, "running a turn") ? "This session is still working. Stop it first, then try again."
                : Has(message, "closed") ? "This session is closed. Start a new session to keep going."
                : Has(message, "suspended") || Has(message, "paused") ? "This session was paused when the app closed. Open its menu and choose Continue this session, then try again."
                : null;
        }

        if (string.Equals(code, ErrorCodes.EntityNotFound.Value, StringComparison.Ordinal))
        {
            return Has(message, "deleted") ? "This session was deleted. Start a new session to keep going."
                : Has(message, "session") ? "This session is no longer there. Start a new session to keep going."
                : null;
        }

        return Table.GetValueOrDefault(code);
    }

    private static bool Has(string message, string words) => message.Contains(words, StringComparison.OrdinalIgnoreCase);

    private static string Sentence(string words)
    {
        string trimmed = words.Trim();
        return trimmed.Length == 0 || trimmed[^1] is '.' or '?' or '…' ? trimmed : trimmed + ".";
    }

    [GeneratedRegex(@"\(?\bAG1-[A-Z0-9]+-[0-9]+\b\)?:?", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 200)]
    private static partial Regex CodePattern();

    [GeneratedRegex(@"\b[Ss]ession\s+'?ses_[0-9a-f]{32}'?", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 200)]
    private static partial Regex SessionIdPattern();

    [GeneratedRegex(@"'?\b[a-z]{3}_[0-9a-f]{32}\b'?", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 200)]
    private static partial Regex IdPattern();

    [GeneratedRegex(@"\b(Suspended|Active|Closed)\b", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 200)]
    private static partial Regex StatePattern();

    [GeneratedRegex(@"\bHost\b(?!-)", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 200)]
    private static partial Regex HostPattern();

    [GeneratedRegex(@"\s{2,}", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 200)]
    private static partial Regex SpacePattern();
}
