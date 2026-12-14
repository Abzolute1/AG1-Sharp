namespace Ag1.Kernel.Execution;

/// <summary>The reasons the kernel itself records for a denial, beside those of the policy engine.</summary>
internal static class Reasons
{
    /// <summary>The tier the tool needs cannot be started for this workspace.</summary>
    public const string TierUnavailable = "TierUnavailable";

    /// <summary>The user answered no.</summary>
    public const string UserDenied = "UserDenied";

    /// <summary>
    /// The client the question was shown to had nobody at it, and denied so as not to keep an unattended run waiting (2026-12-11): nobody
    /// answered no. Recorded in <c>op.denied</c> as any other reason code; the events and their shape are those of a user's denial.
    /// </summary>
    public const string Unattended = "Unattended";

    /// <summary>The answer was for another action than the one that was shown.</summary>
    public const string AnswerDigestMismatch = "AnswerDigestMismatch";

    /// <summary>The answer approved, but did not show that every field had been displayed in full (revision 19, S-P3-42).</summary>
    public const string NotFullyDisplayed = "NotFullyDisplayed";
}
