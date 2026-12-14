using System.Globalization;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Hosting;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Approvals;

/// <summary>
/// One request for the owner's approval as the dialog shows it (design spec §7.10, P6.4 contract 4; plan revision 83,
/// design notes C28). It shows what <c>approval.requested</c> carried and decides nothing: Approve is offered
/// only once every field has been read whole and the request has not expired, the answer carries the digest that was shown and
/// the display digests of the fields as received, and only the Host's <c>Accepted</c> and <c>approval.closed</c> say what became
/// of it. The countdown is a display of the Host's <c>expiresUtc</c> (C3's approval timer). Since plan revision 97 (C41) the fields
/// to read are those that are not details; the details, what the Host fixed, are shown under Details and gate nothing, and the
/// countdown is drawn only in the last minute.
/// </summary>
public sealed partial class ApprovalViewModel : ObservableObject
{
    private readonly TimeProvider _time;
    private readonly ReadCoverage _coverage = new();
    private readonly bool[] _read;
    private bool _saidMinute;
    private bool _saidSeconds;

    public ApprovalViewModel(ApprovalRequestedBody request, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(request);
        Request = request;
        _time = time;
        ApprovalFieldItem[] all = [.. request.Fields.Select(static (field, index) => new ApprovalFieldItem(index, field.Label, ApprovalText.Shown(field.Value), field.Detail == true))];
        Fields = [.. all.Where(static field => !field.Detail)];
        Details = [.. all.Where(static field => field.Detail)];
        _read = new bool[Fields.Count];
        Tick();
    }

    /// <summary>The request as the Host sent it.</summary>
    public ApprovalRequestedBody Request { get; }

    /// <summary>The request's id, as the Host formats it.</summary>
    public string ApprovalId => TypedId.Format(Request.ApprovalId);

    /// <summary>The fields to read before Approve, what the model supplied or the owner is asked about, in the Host's order.</summary>
    public IReadOnlyList<ApprovalFieldItem> Fields { get; }

    /// <summary>What the Host fixed, shown under Details and not read before Approve (C41), in the Host's order.</summary>
    public IReadOnlyList<ApprovalFieldItem> Details { get; }

    /// <summary>What is asked, in the desktop's own words.</summary>
    public string Heading => Request.Subject switch
    {
        ApprovalSubjects.WorkspaceGrant => "Grant a workspace?",
        ApprovalSubjects.WorkspaceRevoke => "Revoke a workspace?",
        ApprovalSubjects.ToolchainGrant => "Let the sandbox use a toolchain?",
        ApprovalSubjects.ToolchainRevoke => "Revoke a toolchain?",
        ApprovalSubjects.PolicySet => "Change the policy?",
        ApprovalSubjects.SecretSet => "Store a key?",
        ApprovalSubjects.SecretDelete => "Remove a key?",
        ApprovalSubjects.HostUninstall => "Undo what AG1 Sharp set up on this PC?",
        ApprovalSubjects.SessionMode => "Change the session's mode?",
        ApprovalSubjects.GoalReview => "Confirm your review of the goal?",
        ApprovalSubjects.GoalResume => "Resume the goal?",
        ApprovalSubjects.BudgetResolve => "Review the goal's unresolved usage?",
        ApprovalSubjects.VerifierActivate => "Activate a verifier?",
        ApprovalSubjects.Undo => "Undo a change?",
        _ => "Allow " + Request.Tool + "?",
    };

    /// <summary>The sheet's short question (v11, stage D): "Run this command?" for a command, else <see cref="Heading"/>.</summary>
    public string Question => string.Equals(Request.Subject, ApprovalSubjects.Operation, StringComparison.Ordinal) && ApprovalWords.Question(Request.Tool) is { } question ? question : Heading;

    /// <summary>The one plain sentence of what it can touch and why the owner is asked; the app's words, never the model's.</summary>
    public string Sentence => ApprovalWords.Sentence(Request);

    /// <summary>What an answer covers, in a few words, beside the digest: "Covers this exact command, once".</summary>
    public string Covers => ApprovalWords.Covers(Request.Tool);

    /// <summary>Whether it asks to accept a goal's plan, which waits under the composer until the owner opens it.</summary>
    public bool IsPlan => Request.Reasons.Contains(AskReason.PlanAcceptance);

    /// <summary>
    /// The field the sheet draws large (v11, stage D): the command of a command, the diff or content of a write or an edit, the page
    /// of a fetch, the query of a search, a plan's title. An index into <see cref="Fields"/>; -1 when the request has none such, and
    /// every field is a row.
    /// </summary>
    public int HeroIndex
    {
        get
        {
            string[] labels = Request.Tool switch
            {
                "shell" or "job" => ["Command"],
                "write" or "edit" => ["Diff", "Content"],
                "web_fetch" => ["Page"],
                "web_search" => ["Search"],
                "submit_plan" => ["Plan"],
                _ => [],
            };
            for (int index = 0; index < Fields.Count; index++)
            {
                if (labels.Contains(Fields[index].Label, StringComparer.Ordinal))
                {
                    return index;
                }
            }

            return -1;
        }
    }

    /// <summary>Whether the field drawn large is a unified diff, drawn as one.</summary>
    public bool HeroIsDiff => HeroIndex >= 0 && string.Equals(Fields[HeroIndex].Label, "Diff", StringComparison.Ordinal);

    /// <summary>The time left in the sheet's title row, for example <c>9:42</c>; empty once it has run out.</summary>
    [ObservableProperty]
    public partial string TimeLeft { get; private set; } = string.Empty;

    /// <summary>Where it would run and why it is asked.</summary>
    public string Facts => Capital(string.Join(" · ", new[]
    {
        Request.Tier is { } tier ? TierWords(tier) : "the background service itself",
        "asked because " + string.Join(", ", Request.Reasons.Select(static reason => Words(reason.ToString()))),
    }));

    /// <summary>Whether an Approve asks Windows Hello first (plan revision 92, C36).</summary>
    public bool HelloRequired => Request.HelloRequired == true;

    /// <summary>What the dialog says beforehand when Approve asks Windows Hello; empty otherwise.</summary>
    public string HelloHint => HelloRequired ? "Approve asks for Windows Hello first." : string.Empty;

    /// <summary>Why the last Approve sent nothing because Windows Hello did not confirm it; empty otherwise.</summary>
    [ObservableProperty]
    public partial string HelloNote { get; private set; } = string.Empty;

    /// <summary>Whether the request runs outside containment (T4).</summary>
    public bool IsOutsideContainment => Request.Tier == ContainmentTier.HostControl;

    /// <summary>The tainted session's banner (contract 4), naming its sources; empty when the session is not tainted.</summary>
    public string TaintBanner => !Request.Tainted
        ? string.Empty
        : Request.TaintSources is { Count: > 0 } sources
            ? "This session took in content from outside the workspace, from " + string.Join(", ", sources.Select(ApprovalText.Shown)) + ". What it asks may come from that content."
            : "This session took in content from outside the workspace. What it asks may come from that content.";

    /// <summary>Whether the taint banner shows.</summary>
    public bool IsTainted => Request.Tainted;

    /// <summary>The digest's text form, for its copy control (rule 3).</summary>
    public string FullDigest => Request.ActionDigest.ToString();

    /// <summary>The digest's first 12 hex digits (rule 3).</summary>
    public string DigestPrefix => FullDigest.Replace("sha256:", string.Empty, StringComparison.Ordinal)[..12];

    /// <summary>How many fields are still to be read whole.</summary>
    public int Unread => _read.Count(static read => !read);

    /// <summary>Whether every field has been read whole.</summary>
    public bool AllRead => Unread == 0;

    /// <summary>What the dialog says about reading, until all is read.</summary>
    public string ReadHint => AllRead || IsSmall
        ? string.Empty
        : string.Create(CultureInfo.CurrentCulture, $"Scroll to the end to approve: {Unread} of {Fields.Count} not yet read.");

    /// <summary>The time left, for example <c>4:59 left</c>; how the request ended once it has.</summary>
    [ObservableProperty]
    public partial string Countdown { get; private set; } = string.Empty;

    /// <summary>Whether the countdown is drawn: in the last minute and at expiry (C41).</summary>
    [ObservableProperty]
    public partial bool ShowsCountdown { get; private set; }

    /// <summary>What a screen reader is told about the time, at 60 s and at 10 s (contract 4); empty otherwise.</summary>
    [ObservableProperty]
    public partial string Announcement { get; private set; } = string.Empty;

    /// <summary>Whether the request's time has run out (rule 5).</summary>
    [ObservableProperty]
    public partial bool IsExpired { get; private set; }

    /// <summary>Whether an answer is on its way or given, or the request was closed: nothing more can be sent.</summary>
    [ObservableProperty]
    public partial bool IsSettled { get; private set; }

    /// <summary>What became of the request, in words, once it settled; empty before.</summary>
    [ObservableProperty]
    public partial string Outcome { get; private set; } = string.Empty;

    /// <summary>Whether Approve may be pressed: every field read, not expired, not settled.</summary>
    public bool CanApprove => (IsSmall || AllRead) && !IsExpired && !IsSettled;

    /// <summary>
    /// Whether the owner's "Approval cards: Small" (2026-12-13) lets this be approved from the small card, before every field was read;
    /// the answer then reports only the fields that were shown in full (<see cref="Shown"/>). False, every field is read first, as before.
    /// </summary>
    public bool IsSmall => Request.Small == true;

    /// <summary>The display digests of the fields shown in full so far, in their order: what an approval reports, and nothing more.</summary>
    public IReadOnlyList<Sha256Digest> Shown()
    {
        IReadOnlyList<Sha256Digest> all = Request.DisplayDigests();
        return [.. all.Where((_, at) => at < _read.Length && _read[at])];
    }

    /// <summary>Whether Deny may be pressed.</summary>
    public bool CanDeny => !IsSettled;

    /// <summary>
    /// Takes in one view of the request: the viewport from <paramref name="top"/> to <paramref name="bottom"/>, and each field's
    /// top and bottom, all in the viewer's content coordinates. A field is read once all of it has been shown.
    /// </summary>
    public void Viewed(double top, double bottom, IReadOnlyList<(double Top, double Bottom)> fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        _coverage.Show(top, bottom);
        bool changed = false;
        for (int index = 0; index < _read.Length && index < fields.Count; index++)
        {
            if (!_read[index] && _coverage.Covers(fields[index].Top, fields[index].Bottom))
            {
                _read[index] = changed = true;
            }
        }

        if (changed)
        {
            Changed();
        }
    }

    /// <summary>Redraws the countdown against the Host's expiry; at expiry Approve is disabled.</summary>
    public void Tick()
    {
        TimeSpan left = Request.ExpiresUtc - _time.GetUtcNow();
        if (left <= TimeSpan.Zero)
        {
            if (!IsExpired)
            {
                IsExpired = true;
                TimeLeft = string.Empty;
                ShowsCountdown = true;
                Countdown = "This request has expired. No approval can be applied.";
                Announcement = "The request has expired.";
                Changed();
            }

            return;
        }

        int seconds = (int)Math.Ceiling(left.TotalSeconds);
        TimeLeft = string.Create(CultureInfo.CurrentCulture, $"{seconds / 60}:{seconds % 60:00}");
        Countdown = TimeLeft + " left";
        ShowsCountdown = seconds <= 60;
        if (seconds <= 10 && !_saidSeconds)
        {
            (_saidSeconds, _saidMinute, Announcement) = (true, true, "10 seconds left to answer.");
        }
        else if (seconds <= 60 && !_saidMinute)
        {
            (_saidMinute, Announcement) = (true, "One minute left to answer.");
        }
    }

    /// <summary>Sends an approval; nothing when Approve may not be pressed.</summary>
    public Task ApproveAsync(HostConnection connection, CancellationToken cancellationToken) => ApproveAsync(connection, hello: null, cancellationToken);

    /// <summary>Whether the request takes an answer for the rest of the session: the full-rights question.</summary>
    public bool OffersSession => ApprovalWords.Answers(Request).ForSession.Length > 0;

    /// <summary>
    /// Sends an approval, after Windows Hello confirms it when the request needs that; nothing when Approve may not be
    /// pressed, and nothing, the request staying open, when Windows Hello does not confirm it.
    /// </summary>
    public Task ApproveAsync(HostConnection connection, IHelloVerifier? hello, CancellationToken cancellationToken) => ApproveAsync(connection, hello, forSession: false, cancellationToken);

    /// <summary>Approves, for the rest of the session too when <paramref name="forSession"/> and the request takes it.</summary>
    public async Task ApproveAsync(HostConnection connection, IHelloVerifier? hello, bool forSession, CancellationToken cancellationToken)
    {
        if (!CanApprove)
        {
            return;
        }

        if (HelloRequired)
        {
            HelloResult result = hello is null
                ? HelloResult.Unavailable
                : await hello.VerifyAsync("Approve " + Heading.TrimEnd('?').ToLowerInvariant() + " in AG1 Sharp", cancellationToken).ConfigureAwait(false);
            if (result != HelloResult.Verified)
            {
                HelloNote = result == HelloResult.Unavailable
                    ? "Windows Hello cannot be asked on this PC, so this cannot be approved. Deny it, or set up Windows Hello and try again."
                    : "Windows Hello did not confirm it; nothing was approved. Approve again to retry.";
                return;
            }
        }

        await AnswerAsync(connection, ApprovalDecision.Approve, cancellationToken, helloVerified: HelloRequired, forSession: forSession && OffersSession).ConfigureAwait(false);
    }

    /// <summary>Sends a denial; nothing once settled.</summary>
    public Task DenyAsync(HostConnection connection, CancellationToken cancellationToken) =>
        CanDeny ? AnswerAsync(connection, ApprovalDecision.Deny, cancellationToken) : Task.CompletedTask;

    /// <summary>The Host closed the request (<c>approval.closed</c>), for <paramref name="reason"/>.</summary>
    public void Closed(string? reason) => Settle(reason switch
    {
        "expired" => "The request expired before it was answered.",
        "cancelled" => "The request was withdrawn: the turn ended or was stopped.",
        "policyChanged" => "The request was withdrawn: the policy changed.",
        _ => Outcome.Length > 0 ? Outcome : "The request was answered.",
    });

    /// <summary>The connection ended while the request was open.</summary>
    public void Lost() => Settle("The connection to the background service ended. The background service denies a request whose last owner leaves.");

    /// <summary>A tier in words.</summary>
    public static string TierWords(ContainmentTier tier) => tier switch
    {
        ContainmentTier.ReadOnly => "runs contained, reading only",
        ContainmentTier.Write => "runs contained, writing the workspace",
        ContainmentTier.WriteNet => "runs contained, with the background service's web access",
        ContainmentTier.HostControl => "runs outside containment",
        _ => "no tier",
    };

    private static string Capital(string words) => words.Length == 0 ? words : char.ToUpperInvariant(words[0]) + words[1..];

    private static string Words(string name) => Ag1.Desktop.Presentation.TaskPane.RecordRow.Words(name);

    private async Task AnswerAsync(HostConnection connection, ApprovalDecision decision, CancellationToken cancellationToken, bool helloVerified = false, bool forSession = false)
    {
        ArgumentNullException.ThrowIfNull(connection);
        Settle(decision == ApprovalDecision.Approve ? "Sending the approval…" : "Sending the denial…");
        var answer = new ApprovalAnswerBody(Request.ApprovalId, Request.ActionDigest, decision, decision == ApprovalDecision.Approve ? Shown() : null, helloVerified ? true : null, forSession ? true : null);
        try
        {
            ApprovalAnswerResultBody result = await connection.CallAsync<ApprovalAnswerBody, ApprovalAnswerResultBody>(UiMethods.ApprovalAnswer, answer, cancellationToken).ConfigureAwait(false);
            Outcome = !result.Accepted
                ? "The background service did not take this answer: the request is no longer open."
                : decision == ApprovalDecision.Approve ? "Approved. The background service took the answer." : "Denied. The background service took the answer.";
        }
        catch (Exception failed) when (failed is HostCallException or IOException or ObjectDisposedException or OperationCanceledException)
        {
            Outcome = failed is HostCallException refused
                ? HostRefusals.Words(refused, "The answer was not taken.")
                : "The answer could not be sent: the connection to the background service ended. The background service denies a request nobody answers.";
        }
    }

    private void Settle(string outcome)
    {
        IsSettled = true;
        Outcome = outcome;
        Changed();
    }

    private void Changed()
    {
        OnPropertyChanged(nameof(Unread));
        OnPropertyChanged(nameof(AllRead));
        OnPropertyChanged(nameof(ReadHint));
        OnPropertyChanged(nameof(CanApprove));
        OnPropertyChanged(nameof(CanDeny));
    }
}
