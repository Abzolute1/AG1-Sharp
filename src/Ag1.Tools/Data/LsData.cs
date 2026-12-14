using System.Text.Json.Serialization;

namespace Ag1.Tools.Data;

/// <summary>
/// What <c>ls</c> found. <c>Truncated</c> says that more entries exist than are listed; <c>CutFolders</c> names the
/// folders with more than 10,000 entries, of which only the first 10,000 were read (audit T15). <c>Missing</c> says that the folder
/// asked for does not exist: an answer, not a failed call (2026-12-12); written only when it is true.
/// </summary>
public sealed record LsData(
    string Path,
    IReadOnlyList<LsEntry> Entries,
    bool Truncated,
    IReadOnlyList<string>? CutFolders = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Missing = false);
