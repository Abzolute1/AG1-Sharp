namespace Ag1.Domain.Tools;

/// <summary>
/// The words shared by the tools that render a command's result and the Kernel that keeps a long output whole (2026-12-11).
/// </summary>
public static class KeptOutputWords
{
    /// <summary>
    /// The receipt data's member the Kernel sets, for the result it shows, when the output is shown from an artifact: the
    /// renderer then shows no part of it, and the Kernel adds its start, its failure lines and its end.
    /// </summary>
    public const string Member = "kept";

    /// <summary>
    /// The words that end the <c>output:</c> line of a result whose output was kept whole. That line comes before anything the
    /// command printed, so a command cannot write it there.
    /// </summary>
    public const string Ending = "too long to show whole, so it is stored whole; its start, the lines that speak of failures and its end follow";

    /// <summary>The artifact contains a prefix because the process exceeded its output limit.</summary>
    public const string Truncated = "only the start was saved because the command exceeded its output limit";

    /// <summary>The description of a saved command log, shared by shell and check.</summary>
    public static string Description(bool outputLimit) => outputLimit ? Truncated : Ending;

    /// <summary>
    /// The words that end the <c>output:</c> line of a result whose output was too long to show whole and could not be stored (a full
    /// disk): the Kernel sets <see cref="Member"/> false, and the end the tool host kept follows as before.
    /// </summary>
    public const string Lost = "too long to show whole, and it could not be stored, so only its end follows and the rest cannot be read back";
}
