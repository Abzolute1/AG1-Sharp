namespace Ag1.Host.GitHub;

/// <summary>
/// A GitHub connection being made (2026-12-03): GitHub's device sign-in or the GitHub CLI's, each showing the owner a one-time code to
/// enter on GitHub's own page, then giving the token GitHub issued once the owner approved it there. The token is handed over once and
/// never kept here.
/// </summary>
internal abstract class GitHubFlow
{
    /// <summary>The page the owner enters the code on.</summary>
    public const string DevicePage = "https://github.com/login/device";

    /// <summary>The flow's id.</summary>
    public required string Id { get; init; }

    /// <summary><c>device</c> or <c>cli</c>.</summary>
    public abstract string Way { get; }

    /// <summary>The one-time code; null when none is needed (the CLI was signed in already).</summary>
    public string? Code { get; protected init; }

    /// <summary>When the code stops working; null when not known.</summary>
    public DateTimeOffset? ExpiresAt { get; protected init; }

    /// <summary>How often to ask, in seconds.</summary>
    public int IntervalSeconds { get; protected set; } = 5;

    /// <summary>Where the flow stands now; the token once, when GitHub issued it.</summary>
    public abstract Task<GitHubFlowStep> PollAsync(CancellationToken cancellationToken);

    /// <summary>Ends the flow: a program it started is stopped, and a token it held and did not hand over is cleared.</summary>
    public virtual ValueTask EndAsync() => ValueTask.CompletedTask;
}
