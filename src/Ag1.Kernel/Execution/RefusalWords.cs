using Ag1.Domain.Policy;

namespace Ag1.Kernel.Execution;

/// <summary>
/// What the model is told of an action that did not run because it was refused, expired or voided (row D-P8-103, plan revision 180):
/// one or two plain sentences that say what happened and what to do next — whether trying again can help, what to use instead, or that
/// the user has to act. The journal keeps the reason as it was; only the words change, and the stable code stays on the line.
/// </summary>
internal static class RefusalWords
{
    /// <summary>The words for an operation of <paramref name="tool"/> the policy or the user denied for <paramref name="reason"/>.</summary>
    public static string Denied(string tool, string? reason)
    {
        bool web = AccessLevels.IsWebTool(tool);
        return reason switch
        {
            Reasons.UserDenied when string.Equals(tool, KernelTools.SubmitPlan, StringComparison.Ordinal) =>
                "The user rejected the plan; nothing was changed. The <plan> section says what they said, if anything: revise the draft (op update, op add, op cancel) and send op submit again.",
            Reasons.UserDenied => web
                ? "The user chose not to allow this web request, so it was not made. Do not try it again unless the user asks."
                : "The user said no, so it did not run. Do not try it in another form: say what you wanted to do and why, and go on with what is allowed.",
            Reasons.Unattended => web
                ? "Nobody is at the terminal to approve this web request; the run is unattended, so it was not made. Trying again will not help; go on with what runs unasked, and say what is left."
                : "Nobody is at the terminal to approve this; the run is unattended, so it was not run. Trying again will not help; go on with what runs unasked, and say what is left.",
            Reasons.AnswerDigestMismatch or Reasons.NotFullyDisplayed =>
                "The approval did not match this exact action, so it did not run. You may make the same call once more; the user is asked again.",
            Reasons.TierUnavailable =>
                "The sandbox this tool needs cannot run on this PC now, so it did not run. Trying again will not help; tell the user, who has to fix the setup.",
            nameof(DenyReason.Headless) => web
                ? "This chat's access level asks before each web request, and nobody was there to answer, so it was not made. The user can choose Standard or Full access for this chat."
                : "This needs the user's yes and nobody was there to answer, so it did not run. Trying again will not help; go on with what runs unasked, and say what is left.",
            nameof(DenyReason.PlanningPhase) =>
                "While the goal is being planned only reading runs, so this did not run. Put it in your plan; it can run once the user accepts the plan.",
            nameof(DenyReason.VerificationBudgetOnly) =>
                "Only verification is left of the goal's budget, so this did not run. Run check, then complete, or tell the user what is left.",
            nameof(DenyReason.ReadOnlyMode) => web
                ? "This chat's access level lets nothing reach the web, so it was not made. Trying again will not help; the user can choose another access level."
                : "This chat's access level does not allow this, so it did not run. Trying again will not help; the user can choose another access level.",
            nameof(DenyReason.Contained) =>
                "This chat's access level never runs a command with the user's own rights, so it did not run. Trying again will not help; the user can choose Standard or Full access.",
            nameof(DenyReason.UndeclaredEffect) =>
                "This tool declares no effect the policy knows, so it never runs. Use another tool.",
            _ => web
                ? "This web request was not allowed in this chat, so it was not made. Do not try it again; tell the user what you wanted to look up."
                : "This was not allowed in this chat, so it did not run. Do not try it again; tell the user what you wanted to do.",
        };
    }

    /// <summary>The words for an action whose request for approval expired.</summary>
    public const string Expired =
        "The user did not answer the request for approval in time, so the action did not run. If it is still needed you may make the call once more, and the user is asked again; otherwise go on without it.";

    /// <summary>The words for an action whose approval could no longer be used for <paramref name="reason"/>.</summary>
    public static string Voided(string? reason) => reason switch
    {
        nameof(Domain.StateMachines.VoidReason.WorkspaceMutated) =>
            "The approval could no longer be used: the workspace changed while the user was asked, so the action did not run. Read again what changed, then make the call again if it is still right.",
        nameof(Domain.StateMachines.VoidReason.PolicyChanged) =>
            "The approval could no longer be used: the access rules changed while the user was asked, so the action did not run. Make the call again if it is still needed; the new rules decide it.",
        _ => "The approval could no longer be used, so the action did not run. Make the call again if it is still needed; the user is asked again.",
    };
}
