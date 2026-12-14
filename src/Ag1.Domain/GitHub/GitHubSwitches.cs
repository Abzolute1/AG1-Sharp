namespace Ag1.Domain.GitHub;

/// <summary>
/// The owner's three GitHub switches beside the access table (GitHub stage 2, 2026-12-03), kept with it and changed with it.
/// </summary>
/// <param name="AskAfterOutside">
/// "Ask before a model writes to another repository after it has read outside content": on, the guard after untrusted content asks in
/// every access level; off, it does not ask in Full access (it still asks in Standard and Autonomous). On by default.
/// </param>
/// <param name="CoAuthor">"Add the model as co-author on commits it makes": a <c>Co-authored-by</c> trailer naming the model. Off by default.</param>
/// <param name="FullRightsSignIn">
/// "Commands run with my full rights may use my own git and GitHub CLI sign-in": off, such commands find no GitHub sign-in in git's
/// credential helpers or the GitHub CLI. Off by default.
/// </param>
public sealed record GitHubSwitches(bool AskAfterOutside, bool CoAuthor, bool FullRightsSignIn)
{
    /// <summary>The switches of a product that was never told otherwise.</summary>
    public static GitHubSwitches Defaults { get; } = new(AskAfterOutside: true, CoAuthor: false, FullRightsSignIn: false);
}
