using Ag1.Domain.Authority;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;

namespace Ag1.Testing.Approvals;

/// <summary>
/// The deterministic approver of the tests (design spec §5.4): it answers each question with the next step of
/// its script and remembers every view it was shown. A question the script has no answer for fails the test.
/// </summary>
public sealed class ScriptedApprovalPresenter : IApprovalPresenter
{
    private readonly Lock _gate = new();
    private readonly Queue<Func<ApprovalView, CancellationToken, ValueTask<ApprovalAnswer>>> _script = new();
    private readonly List<ApprovalView> _shown = [];

    /// <inheritdoc />
    public bool IsAttached { get; set; } = true;

    /// <summary>Every view shown so far, in order.</summary>
    public IReadOnlyList<ApprovalView> Shown
    {
        get
        {
            lock (_gate)
            {
                return [.. _shown];
            }
        }
    }

    /// <summary>Answers the next question with yes, carrying the digest that was shown.</summary>
    public ScriptedApprovalPresenter Approve(Func<ApprovalView, Task>? before = null) => Answer(ApprovalDecision.Approve, before);

    /// <summary>Answers the next question with no.</summary>
    public ScriptedApprovalPresenter Deny(Func<ApprovalView, Task>? before = null) => Answer(ApprovalDecision.Deny, before);

    /// <summary>Answers the next question with yes, but for another action than the one that was shown.</summary>
    public ScriptedApprovalPresenter ApproveAnotherAction(Sha256Digest digest) =>
        Then((view, _) => ValueTask.FromResult(new ApprovalAnswer(view.ApprovalId, digest, ApprovalDecision.Approve, Displayed(view))));

    /// <summary>Approves the action shown, but without reporting that its fields were displayed (revision 19, S-P3-42).</summary>
    public ScriptedApprovalPresenter ApproveWithoutDisplaying() =>
        Then((view, _) => ValueTask.FromResult(new ApprovalAnswer(view.ApprovalId, view.ActionDigest, ApprovalDecision.Approve)));

    /// <summary>What a presenter reports once it has shown <paramref name="view"/> in full: its fields that are not details (plan revision 97, C41).</summary>
    public static IReadOnlyList<Sha256Digest> Displayed(ApprovalView view) => ApprovalField.Reported(view.Fields);

    /// <summary>Leaves the next question unanswered until it is withdrawn.</summary>
    public ScriptedApprovalPresenter NeverAnswer(Func<ApprovalView, Task>? before = null) => Then(async (view, cancellationToken) =>
    {
        if (before is not null)
        {
            await before(view);
        }

        await Waiting.UntilCancelledAsync(cancellationToken);
        return new ApprovalAnswer(view.ApprovalId, view.ActionDigest, ApprovalDecision.Deny);
    });

    /// <summary>Answers the next question with <paramref name="step"/>.</summary>
    public ScriptedApprovalPresenter Then(Func<ApprovalView, CancellationToken, ValueTask<ApprovalAnswer>> step)
    {
        lock (_gate)
        {
            _script.Enqueue(step);
        }

        return this;
    }

    /// <inheritdoc />
    public ValueTask<ApprovalAnswer> PresentAsync(ApprovalView view, CancellationToken cancellationToken)
    {
        Func<ApprovalView, CancellationToken, ValueTask<ApprovalAnswer>> step;
        lock (_gate)
        {
            _shown.Add(view);
            if (!_script.TryDequeue(out step!))
            {
                throw new InvalidOperationException($"The presenter's script has no answer for the approval of '{view.Tool}'.");
            }
        }

        return step(view, cancellationToken);
    }

    private ScriptedApprovalPresenter Answer(ApprovalDecision decision, Func<ApprovalView, Task>? before) => Then(async (view, _) =>
    {
        if (before is not null)
        {
            await before(view);
        }

        return new ApprovalAnswer(view.ApprovalId, view.ActionDigest, decision, decision == ApprovalDecision.Approve ? Displayed(view) : null);
    });
}
