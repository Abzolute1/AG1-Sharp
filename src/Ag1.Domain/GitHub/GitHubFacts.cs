namespace Ag1.Domain.GitHub;

/// <summary>
/// What the owner's GitHub table said of one action, as the policy reads it (2026-12-03): whether the table lets it run or asks first,
/// whether it writes, and whether it writes somewhere the guard after untrusted content watches. The access level and the taint are the
/// policy's own; <see cref="GitHubDecision.Question"/> joins the three, for the policy and for <see cref="GitHubDecision.Decide"/> alike.
/// A refused action never reaches the policy.
/// </summary>
/// <param name="Setting">The table's setting: <see cref="GitHubClassSetting.Allowed"/> or <see cref="GitHubClassSetting.Ask"/>.</param>
/// <param name="Write">Whether the action writes.</param>
/// <param name="Watched">
/// Whether the action, were it a write after untrusted content, asks: its repository is not one of the chat folder's, or it is public
/// (or not known to be private) while the folder's own repository is private (or not known to be public).
/// </param>
/// <param name="GuardInFullAccess">
/// The owner's switch "Ask before a model writes to another repository after it has read outside content" (stage 2): when off, the guard
/// does not ask in Full access; it still asks in Standard and Autonomous.
/// </param>
public sealed record GitHubFacts(GitHubClassSetting Setting, bool Write, bool Watched, bool GuardInFullAccess = true);
