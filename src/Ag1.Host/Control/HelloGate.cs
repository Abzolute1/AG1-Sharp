using Ag1.Contracts.Ipc;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;

namespace Ag1.Host.Control;

/// <summary>
/// Windows Hello as the Host enforces it (P6.4 contract 6; plan revision 92, design notes C36). With the
/// policy's setting on, an operation at T4 or with the <c>HostControl</c> effect, and every host-control question, is
/// approved only with <c>helloVerified</c>. Without it the answer is refused and not taken, so the question stays open; a
/// deny never needs it. The Host cannot see Windows Hello itself: only the owner's desktop, for its own window, can ask it,
/// and its answer is the owner's report.
/// </summary>
internal static class HelloGate
{
    /// <summary>Whether <paramref name="view"/> is of the kind Windows Hello guards when the setting is on.</summary>
    public static bool Guards(ApprovalView view) =>
        view.Tier == ContainmentTier.HostControl || view.Effect == ToolEffect.HostControl;

    /// <summary>The question's body, marked when an Approve needs Windows Hello.</summary>
    public static ApprovalRequestedBody Mark(ApprovalRequestedBody body, bool required) =>
        required ? body with { HelloRequired = true } : body;

    /// <summary>Refuses an Approve of a question that needs Windows Hello and came without it.</summary>
    /// <exception cref="Ag1Exception"><c>AG1-AUT-016</c>; the answer is not taken.</exception>
    public static void Require(bool required, ApprovalAnswerBody body)
    {
        if (required && body.Decision == ApprovalDecision.Approve && body.HelloVerified != true)
        {
            throw new Ag1Exception(
                ErrorCodes.HelloRequired,
                "This approval needs Windows Hello as well, which only the desktop can ask; nothing was approved, and the question is still open.");
        }
    }
}
