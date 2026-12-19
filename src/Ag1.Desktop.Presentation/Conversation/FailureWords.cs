using Ag1.Domain.Errors;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// Why a step did not succeed, in a few plain words (2026-12-04: "11 to-dos were not added: wrong format", never "11 did not finish"
/// and never a code): the Host's outcome, and for a failure the reason its code stands for. A code the desktop has no words for says
/// nothing rather than show itself; words the Host wrote are kept.
/// </summary>
internal static class FailureWords
{
    /// <summary>The words for the codes a step's failure most often carries.</summary>
    private static readonly Dictionary<string, string> Codes = new(StringComparer.Ordinal)
    {
        [ErrorCodes.ToolArgumentsInvalid.Value] = "wrong format",
        [ErrorCodes.PayloadInvalid.Value] = "wrong format",
        [ErrorCodes.ReferenceUnresolved.Value] = "a cited file changed",
        [ErrorCodes.EntityNotFound.Value] = "not found",
        [ErrorCodes.PreconditionViolated.Value] = "not allowed now",
        [ErrorCodes.ProjectionCapacity.Value] = "the list is full",
        [ErrorCodes.ToolTimedOut.Value] = "took too long",
        [ErrorCodes.PathOutsideRoot.Value] = "outside the folder",
        [ErrorCodes.PathNotFound.Value] = "no such file",
        [ErrorCodes.PathAccessDenied.Value] = "not allowed",
        [ErrorCodes.PathRefused.Value] = "not allowed",
        [ErrorCodes.PathCasMismatch.Value] = "the file changed",
        [ErrorCodes.PathWrongKind.Value] = "not a file",
        [ErrorCodes.ToolHostFailed.Value] = "the tool failed",
        [ErrorCodes.ToolOutputLimit.Value] = "too much output",
        [ErrorCodes.ToolCancelled.Value] = "stopped",
        [ErrorCodes.ToolInterrupted.Value] = "interrupted",
        [ErrorCodes.ToolNotRun.Value] = "the turn ended first",
        [ErrorCodes.EditNoMatch.Value] = "the text to replace was not found",
        [ErrorCodes.EditAmbiguous.Value] = "the text to replace is there more than once",
        [ErrorCodes.EditNoChange.Value] = "nothing to change",
        [ErrorCodes.FileNotText.Value] = "not a text file",
        [ErrorCodes.RegexTimedOut.Value] = "the search took too long",
        [ErrorCodes.JobLimitReached.Value] = "too many background jobs",
        [ErrorCodes.WebPageRefused.Value] = "the site refused",
        [ErrorCodes.WebPageNotText.Value] = "not a text page",
    };

    /// <summary>Why a step with <paramref name="outcome"/> and the Host's <paramref name="detail"/> did not succeed; empty when nothing plain can be said.</summary>
    public static string Reason(string outcome, string? detail) => outcome switch
    {
        "refused" => "wrong format",
        "denied" => "not allowed",
        "cancelled" => "stopped",
        "notRun" => "the turn ended first",
        _ => Detail(detail),
    };

    /// <summary>The Host's detail as a person reads it: the words a code stands for, or its own words when it is not a code; empty otherwise.</summary>
    public static string Detail(string? detail)
    {
        if (detail is not { Length: > 0 } said)
        {
            return string.Empty;
        }

        if (ErrorCode.IsWellFormed(said))
        {
            return Codes.GetValueOrDefault(said, string.Empty);
        }

        // Words of the Host or the tool, one line; a long one is cut.
        string line = said.ReplaceLineEndings(" ").Trim();
        // A failed tool can append its machine code to an already useful explanation.
        // Keep the words on the folded row. The full diagnostic stays in the session record.
        int suffix = line.LastIndexOf(" (AG1-", StringComparison.Ordinal);
        if (suffix > 0 && line.EndsWith(')') && ErrorCode.IsWellFormed(line[(suffix + 2)..^1]))
        {
            line = line[..suffix].TrimEnd();
        }

        return line.Length <= 120 ? line : line[..119] + "…";
    }
}
