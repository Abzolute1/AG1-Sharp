using System.Text.Json.Serialization;
using Ag1.Tools.Text;

namespace Ag1.Tools.Data;

/// <summary>
/// What <c>edit</c> did, or in a preview would do. When an edit could not be applied, <c>FailedEdit</c> is the index of the first
/// that could not and <c>Candidates</c> the advice; otherwise <c>FailedEdit</c> is -1.
/// </summary>
/// <param name="Preview">Whether this was a dry run that changed nothing.</param>
/// <param name="Bytes">The size of the file after the edit.</param>
/// <param name="Replacements">How many replacements were made.</param>
/// <param name="Diff">As much of the diff as the model is shown.</param>
/// <param name="DiffTruncated">Whether <paramref name="Diff"/> is cut.</param>
/// <param name="FailedEdit">The index of the first edit that could not be applied; -1 when none.</param>
/// <param name="Candidates">For that edit: places that equal its old text once whitespace is ignored.</param>
/// <param name="Checks">
/// When an edit could not be applied, each edit of the call as checked: whether it would apply and, when not, why, with the nearest
/// lines of the file (2026-12-11); null when every edit applied in a file in the state the call expected.
/// </param>
/// <param name="Changed">
/// When the file was not in the state the call expected (it changed since this session last read or wrote it): <c>applied</c> when
/// the edit was made all the same, each old text occurring exactly once in the file as it is; otherwise why it was not:
/// <c>edits</c> (an edit cannot apply), <c>replaceAll</c> (an edit replaces every occurrence, which needs the file as this session saw
/// it), <c>moved</c> (the file changed again after the dry run that was shown), or <c>missing</c> (there is no such file). Null when the
/// file was in the state expected.
/// </param>
/// <param name="Expected">With <paramref name="Changed"/>: the sha256 the call expected, the session's last state of the file.</param>
public sealed record EditData(
    bool Preview,
    long Bytes,
    int Replacements,
    string Diff,
    bool DiffTruncated,
    int FailedEdit,
    IReadOnlyList<EditCandidate> Candidates,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<EditCheck>? Checks = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Changed = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Expected = null)
{
    /// <summary>The edit was made in a file that changed since the session's last state of it.</summary>
    public const string Applied = "applied";

    /// <summary>Not made: an edit cannot apply to the file as it is.</summary>
    public const string Edits = "edits";

    /// <summary>Not made: an edit sets replaceAll.</summary>
    public const string ReplaceAll = "replaceAll";

    /// <summary>Not made: the file is not in the state the dry run found.</summary>
    public const string Moved = "moved";

    /// <summary>Not made: there is no such file.</summary>
    public const string Missing = "missing";
}
