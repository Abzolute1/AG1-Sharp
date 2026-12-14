using Ag1.Contracts.Ipc;
using Ag1.Domain.Containment;
using Ag1.Domain.Policy;

namespace Ag1.Desktop.Presentation.Approvals;

/// <summary>
/// The approval sheet's own words for a request (v11, stage D): its short question, the one plain sentence of what it can touch and
/// why the owner is asked, and what the answer covers. Every word is the app's, made from the request's own facts, the tool, the
/// tier, the effect, the subject and the reasons, which the Host fixes; nothing the model wrote is ever part of them (§7.10 rule 7).
/// </summary>
public static class ApprovalWords
{
    /// <summary>The sheet's short question for an operation's tool; null where the subject's own heading says it better.</summary>
    public static string? Question(string tool) => tool switch
    {
        "shell" => "Run this command?",
        "job" => "Start this background job?",
        "write" => "Write this file?",
        "edit" => "Edit this file?",
        "web_fetch" => "Fetch this page?",
        "web_search" => "Search the web?",
        "submit_plan" => "Accept this plan?",
        "preview" => "Let the preview load from this site?",
        _ => null,
    };

    /// <summary>
    /// The answers' words (the owner's levels of 2026-12-03): the full-rights question is Run once, Allow for this session or Don't run;
    /// a page to fetch is Allow once or Don't fetch (no site question since the owner's word of 2026-12-03 that models must not be
    /// hindered on the web); any other request is Approve or Deny. The middle
    /// answer, for the rest of the session, is empty where the Host takes none.
    /// </summary>
    public static (string Approve, string ForSession, string Deny) Answers(ApprovalRequestedBody request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Reasons.Contains(AskReason.FullRights))
        {
            return ("Run once", "Allow for this session", "Don't run");
        }

        return request.Tool switch
        {
            "web_fetch" when string.Equals(request.Subject, Ag1.Domain.Authority.ApprovalSubjects.Operation, StringComparison.Ordinal) => ("Allow once", string.Empty, "Don't fetch"),
            "shell" or "job" when request.Tier == ContainmentTier.HostControl => ("Run once", string.Empty, "Don't run"),
            "preview" => ("Allow", string.Empty, "Don't allow"),
            _ => ("Approve", string.Empty, "Deny"),
        };
    }

    /// <summary>What the answer covers, in a few words: "Covers this exact command, once"; a site of the preview, for its pages.</summary>
    public static string Covers(string tool) => string.Equals(tool, "preview", StringComparison.Ordinal) ? "Covers this site, for the pages of the preview" : "Covers this exact " + tool switch
    {
        "shell" or "job" => "command",
        "write" or "edit" => "change",
        "web_fetch" => "page",
        "web_search" => "search",
        "submit_plan" => "plan",
        _ => "request",
    } + ", once";

    /// <summary>The one plain sentence: what the request can touch, and why the owner is asked.</summary>
    public static string Sentence(ApprovalRequestedBody request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Reasons.Contains(AskReason.PlanAcceptance))
        {
            return "Accepting it lets the goal start on this plan. Until you do, nothing in the workspace changes, and Deny sends it back to planning.";
        }

        string reach = request.Tier switch
        {
            _ when request.Reasons.Contains(AskReason.UserDurableState) => request.Fields.Any(static field => string.Equals(field.Label, ApprovalCard.MemoryLabel, StringComparison.Ordinal))
                ? "Kept for every session in every folder, until you turn it off or delete it in Settings, Memories."
                : "Changes what is kept about you for every session in every folder.",
            _ when string.Equals(request.Tool, "preview", StringComparison.Ordinal) => "Lets the page in the preview load scripts, styles, pictures and fonts from this site. Nothing else on this PC is reached.",
            _ when request.Effect == ToolEffect.StateOnly => "Changes only this session's own notes and state, nothing in the workspace.",
            ContainmentTier.ReadOnly => "Runs contained: it can read this workspace and nothing else, and has no network.",
            ContainmentTier.Write => "Runs contained: it can write this workspace and nothing else, and has no network.",
            ContainmentTier.WriteNet => "Runs contained: it can write this workspace and reach the web through the background service, nothing else.",
            ContainmentTier.HostControl => "Runs outside containment, with every right of your Windows account.",
            _ when request.Effect == ToolEffect.HostControl => "Changes how the background service itself works on this PC.",
            _ => "Is done by the background service itself.",
        };
        string[] why = [.. request.Reasons.Select(Why).Where(static reason => reason.Length > 0).Distinct(StringComparer.Ordinal)];
        return why.Length == 0 ? reach : reach + " You're asked because " + Join(why) + ".";
    }

    /// <summary>Why a reason asks, as the end of "You're asked because …".</summary>
    public static string Why(AskReason reason) => reason switch
    {
        AskReason.HostControl => "it acts with your own rights",
        AskReason.TaintedEgress => "this session took in outside content and this could send data off the machine",
        AskReason.TaintedDurableState => "this session took in outside content and this change outlasts the session",
        AskReason.NetworkTier => "it can reach the network",
        AskReason.ModeRequiresApproval => "this session asks before each change",
        AskReason.NewNetworkOrigin => "it reaches a site this session has not used yet",
        AskReason.PlanAcceptance => "nothing changes until you accept a plan",
        AskReason.McpTool => "this tool is set to ask every time",
        AskReason.ExternalWrite => "it writes to a service off this PC",
        AskReason.FullRights => "the sandbox stopped it and it would run with your full rights",
        AskReason.ProtectedPath => "it changes a file that decides what runs later",
        AskReason.GitHubAskFirst => "your GitHub settings ask first for this",
        AskReason.GitHubOtherRepository => "this chat read outside content and this writes to a GitHub repository that is not this folder's own",
        _ => string.Empty,
    };

    private static string Join(string[] parts) => parts.Length switch
    {
        1 => parts[0],
        2 => parts[0] + " and " + parts[1],
        _ => string.Join(", ", parts[..^1]) + " and " + parts[^1],
    };
}
