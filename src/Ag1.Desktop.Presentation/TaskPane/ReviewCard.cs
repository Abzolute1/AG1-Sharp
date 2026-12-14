using System.Collections.ObjectModel;
using System.Globalization;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Approvals;
using Ag1.Desktop.Presentation.Hosting;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Domain.Ids;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.TaskPane;

/// <summary>
/// What waits for the owner's review of the session's goal (P6.4 contract 3's Review view; plan revision 84,
/// design notes C29), as the Host's <c>review.read</c> gives it, read again with the task. Accept and Return
/// only send <c>goal.review</c>: the Host then asks in the approval dialog, under its rules, and decides. The model's account is
/// shown apart, escaped, and labelled as unverified.
/// </summary>
public sealed partial class ReviewCard : ObservableObject
{
    /// <summary>The heading of the model's account: shown, and not evidence (P4's question uses the same words).</summary>
    public const string SummaryLabel = "The model's own account, not verified";

    private readonly HostConnection _connection;
    private readonly IUiDispatcher _ui;
    private readonly SessionId _sessionId;

    public ReviewCard(HostConnection connection, IUiDispatcher ui, SessionId sessionId)
    {
        _connection = connection;
        _ui = ui;
        _sessionId = sessionId;
    }

    /// <summary>Whether the goal waits for the owner's review.</summary>
    [ObservableProperty]
    public partial bool IsWaiting { get; private set; }

    /// <summary>The goal's objective.</summary>
    [ObservableProperty]
    public partial string Objective { get; private set; } = string.Empty;

    /// <summary>The source revision the review was computed at.</summary>
    [ObservableProperty]
    public partial string SourceRevision { get; private set; } = string.Empty;

    /// <summary>The model's account, escaped; empty when it gave none.</summary>
    [ObservableProperty]
    public partial string Summary { get; private set; } = string.Empty;

    /// <summary>What became of the last decision sent, or why none can be; empty otherwise.</summary>
    [ObservableProperty]
    public partial string Note { get; private set; } = string.Empty;

    /// <summary>Whether a decision is on its way: the dialog asks, and nothing else may be sent.</summary>
    [ObservableProperty]
    public partial bool IsDeciding { get; private set; }

    /// <summary>Why the goal needs the review, in the Host's words.</summary>
    public ObservableCollection<string> Reasons { get; } = [];

    /// <summary>Each pinned verifier with its latest receipt.</summary>
    public ObservableCollection<string> Verifiers { get; } = [];

    /// <summary>The changed paths, with a last line for those not listed.</summary>
    public ObservableCollection<string> ChangedPaths { get; } = [];

    /// <summary>Whether the model gave an account.</summary>
    public bool HasSummary => Summary.Length > 0;

    /// <summary>Whether a decision can be sent: an owner connection, a goal in review, nothing on its way.</summary>
    public bool CanDecide => IsWaiting && !IsDeciding && _connection.IsOwner;

    /// <summary>What the card says of the decision, before it is made.</summary>
    public string Explanation => _connection.IsOwner
        ? "Accept or return the goal. The background service will ask you to confirm, showing the whole review."
        : "This window is not an owner, so it cannot accept or return the goal; the Advanced tab says why.";

    /// <summary>Shows what <c>review.read</c> gave.</summary>
    public void Show(ReviewBody review)
    {
        ArgumentNullException.ThrowIfNull(review);
        IsWaiting = review.Waiting;
        Objective = review.Objective;
        SourceRevision = review.SourceRevision;
        Summary = review.Summary is { } summary ? ApprovalText.Shown(summary) : string.Empty;
        Fill(Reasons, review.Reasons ?? []);
        Fill(Verifiers, review.Verifiers ?? []);
        Fill(ChangedPaths, [.. review.ChangedPaths ?? [], .. review.MorePaths > 0 ? [string.Create(CultureInfo.CurrentCulture, $"and {review.MorePaths} more")] : Array.Empty<string>()]);
        if (ChangedPaths.Count == 0 && review.Waiting)
        {
            ChangedPaths.Add("none");
        }

        OnPropertyChanged(nameof(HasSummary));
        OnPropertyChanged(nameof(CanDecide));
    }

    /// <summary>Reads the review from the Host.</summary>
    public async Task ReadAsync(CancellationToken cancellationToken)
    {
        ReviewBody review = await _connection.CallAsync<ReviewReadBody, ReviewBody>(UiMethods.ReviewRead, new ReviewReadBody(_sessionId), cancellationToken).ConfigureAwait(false);
        _ui.Post(() => Show(review));
    }

    /// <summary>
    /// Sends <c>goal.review</c> with Accept or Return. It returns once the Host has its answer: the owner confirmed or denied in the
    /// dialog. A denial is the Host's refusal and changes nothing.
    /// </summary>
    public async Task DecideAsync(bool accept, CancellationToken cancellationToken)
    {
        if (!CanDecide)
        {
            return;
        }

        _ui.Post(() =>
        {
            IsDeciding = true;
            Note = string.Empty;
            OnPropertyChanged(nameof(CanDecide));
        });
        string note;
        try
        {
            GoalReviewResultBody result = await _connection.CallAsync<GoalReviewBody, GoalReviewResultBody>(UiMethods.GoalReview, new GoalReviewBody(_sessionId, accept ? GoalReviewDecisions.Accept : GoalReviewDecisions.Return), cancellationToken).ConfigureAwait(false);
            note = string.Equals(result.Phase, "completed", StringComparison.Ordinal) ? "Accepted: the goal is completed." : "Returned: the goal goes back to the work.";
        }
        catch (HostCallException refused)
        {
            note = "Nothing changed: " + refused.Message;
        }
        catch (Exception ended) when (ended is IOException or ObjectDisposedException or OperationCanceledException)
        {
            note = "The decision could not be sent: " + ended.Message;
        }

        _ui.Post(() =>
        {
            IsDeciding = false;
            Note = note;
            OnPropertyChanged(nameof(CanDecide));
        });
    }

    private static void Fill(ObservableCollection<string> shown, IReadOnlyList<string> lines)
    {
        shown.Clear();
        foreach (string line in lines)
        {
            shown.Add(ApprovalText.Shown(line));
        }
    }
}
