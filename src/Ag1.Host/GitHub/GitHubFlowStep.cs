namespace Ag1.Host.GitHub;

/// <summary>Where a flow stands.</summary>
/// <param name="State"><c>waiting</c>, <c>connected</c>, <c>failed</c> or <c>expired</c>.</param>
/// <param name="Message">What to do or what happened, in plain words.</param>
/// <param name="Token">The token, once, when connected; the receiver clears it.</param>
internal sealed record GitHubFlowStep(string State, string Message, char[]? Token = null)
{
    /// <summary>For an expiring sign-in: the refresh token, once, when connected; the receiver clears it.</summary>
    public char[]? Refresh { get; init; }

    /// <summary>For an expiring sign-in: how many seconds the access token lasts.</summary>
    public int? AccessSeconds { get; init; }

    /// <summary>For an expiring sign-in: how many seconds the refresh token lasts.</summary>
    public int? RefreshSeconds { get; init; }

    /// <summary>Still waiting for the owner on GitHub.</summary>
    public static GitHubFlowStep Waiting(string message) => new("waiting", message);

    /// <summary>It failed.</summary>
    public static GitHubFlowStep Failed(string message) => new("failed", message);

    /// <summary>Clears the tokens it holds.</summary>
    public void Clear()
    {
        if (Token is { } token)
        {
            Array.Clear(token);
        }

        if (Refresh is { } refresh)
        {
            Array.Clear(refresh);
        }
    }
}
