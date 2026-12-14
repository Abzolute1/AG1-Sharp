namespace Ag1.JournalTool;

/// <summary>The exit codes of <c>ag1s-journal</c> (design spec P1.4 item 9).</summary>
internal static class ExitCodes
{
    /// <summary>The command succeeded; for <c>verify</c>, the journal is valid.</summary>
    public const int Success = 0;

    /// <summary>The command failed for a reason other than the journal's content.</summary>
    public const int Failure = 1;

    /// <summary>The journal failed verification.</summary>
    public const int IntegrityFailure = 2;

    /// <summary>The journal is locked or cannot be read.</summary>
    public const int Unreadable = 3;
}
