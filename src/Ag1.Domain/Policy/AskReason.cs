namespace Ag1.Domain.Policy;

/// <summary>Why the user is asked before an action runs.</summary>
public enum AskReason
{
    /// <summary>Never a reason; the value of an unset field.</summary>
    None = 0,

    /// <summary>F-1: the action has host-control effect or runs in the host-control tier.</summary>
    HostControl,

    /// <summary>F-2: the session is tainted and the action can carry data off the machine.</summary>
    TaintedEgress,

    /// <summary>F-4: the session is tainted and the action changes state that outlives the session.</summary>
    TaintedDurableState,

    /// <summary>F-5: the action runs in the network tier.</summary>
    NetworkTier,

    /// <summary>The mode table asks for this effect in this mode.</summary>
    ModeRequiresApproval,

    /// <summary>The mode table asks the first time a network origin is used in a session.</summary>
    NewNetworkOrigin,

    /// <summary>F-4 (plan revision 38): the action changes what is kept for the user across workspaces; asked in every mode.</summary>
    UserDurableState,

    /// <summary>
    /// A goal's plan is submitted (P4.4 contract 16; plan revision 43, G4): the user's answer is its acceptance, so it is
    /// asked in every mode and no rule allows it.
    /// </summary>
    PlanAcceptance,

    /// <summary>
    /// F-8 (plan revision 112, design notes C11): an MCP tool whose permission is <c>ask</c>, or whose effect is
    /// <c>unknown</c> or <c>consequential</c>, is asked about at every call, in every mode, and no rule allows it.
    /// </summary>
    McpTool,

    /// <summary>
    /// F-9 (plan revision 114, design notes C13): an action that writes to a service off the machine, a GitHub comment or
    /// pull request, is asked about at every call, in every mode, and no rule allows it (P7.4 contract 8).
    /// </summary>
    ExternalWrite,

    /// <summary>
    /// Standard (2026-12-03): a command the sandbox could not run would run again with the user's own rights, outside every
    /// container. Asked for each such command unless the user allowed it for the session; no rule allows it.
    /// </summary>
    FullRights,

    /// <summary>
    /// Standard and Locked down (2026-12-03): a write or edit of a protected file, the harness's own <c>.ag1s/</c> or git's
    /// <c>.git/</c>, whose content decides what runs later.
    /// </summary>
    ProtectedPath,

    /// <summary>
    /// The owner's GitHub table (2026-12-03): the class of the action, such as merging a pull request, is set to "Ask first" for this
    /// repository and model. Asked in every access level; no rule allows it.
    /// </summary>
    GitHubAskFirst,

    /// <summary>
    /// The guard after untrusted content (2026-12-03), in every access level: the session read untrusted content and this writes to a
    /// GitHub repository other than the chat folder's, or to a public one while the folder's own is private. No rule allows it.
    /// </summary>
    GitHubOtherRepository,
}
