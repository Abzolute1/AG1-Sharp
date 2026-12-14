namespace Ag1.Domain.GitHub;

/// <summary>
/// What a class of GitHub actions does under Read and write (decision 3 of the GitHub brief of 2026-12-03): it runs and is shown in the
/// chat, it asks the owner first, or it is refused. Ordered, so that the stricter of two is the smaller.
/// </summary>
public enum GitHubClassSetting
{
    /// <summary>Refused in plain words that say where to change it.</summary>
    Off = 0,

    /// <summary>Asked about every time, in every access level.</summary>
    Ask = 1,

    /// <summary>Runs without asking in Standard and Full access, and is shown in the chat.</summary>
    Allowed = 2,
}
