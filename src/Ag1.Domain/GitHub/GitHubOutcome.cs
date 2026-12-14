namespace Ag1.Domain.GitHub;

/// <summary>What the GitHub decision answers.</summary>
public enum GitHubOutcome
{
    /// <summary>Refused: nothing is sent, and the model and the user read why and where to change it.</summary>
    Refuse = 0,

    /// <summary>Asked: the owner is asked first, with the sentence the approval shows.</summary>
    Ask = 1,

    /// <summary>Runs without asking, and is shown in the chat.</summary>
    Run = 2,
}
