using System.Text.Json.Serialization;

namespace Ag1.Tools.Text;

/// <summary>
/// One edit of a call as checked against the file (2026-12-11): whether it would apply, and when it would not, why, the
/// lines of the file nearest to it and what differs, so that a refused call can be sent again once, corrected, without a read.
/// </summary>
/// <param name="Edit">The index of the edit in the call.</param>
/// <param name="Line">Where its old text starts, from 1, in the text the edit met; for one that cannot apply, the first nearest line; 0 when none.</param>
/// <param name="Problem">Why it cannot apply; null when it would.</param>
/// <param name="Nearest">For an old text that does not occur: the nearest lines of the file, numbered as read numbers them; null when none resembles it.</param>
/// <param name="Differs">For an old text that does not occur: in a few words, what differs from the nearest lines, when that is cheap to say; null otherwise.</param>
public sealed record EditCheck(
    int Edit,
    int Line,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Problem = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Nearest = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Differs = null);
