namespace Ag1.Tools.Data;

/// <summary>
/// What <c>grep</c> found. Files that are not text or are too large are counted as skipped. <c>Truncated</c> says that
/// the search stopped at its limit or its result budget; <c>Coverage</c>, when present, what the walk left out.
/// </summary>
/// <param name="Matches">The matching lines, with their context lines among them, in file and line order; empty unless the output is <c>content</c>.</param>
/// <param name="FilesSearched">How many files were searched.</param>
/// <param name="FilesSkipped">How many files were not searched because they are not text or too large.</param>
/// <param name="Truncated">Whether the search stopped at its limit or its result budget.</param>
/// <param name="Output">What was asked for: <c>content</c>, <c>files</c> or <c>count</c>.</param>
/// <param name="Files">For <c>files</c> and <c>count</c>: the files with a match.</param>
/// <param name="Coverage">What the walk left out; null when it left out nothing.</param>
public sealed record GrepData(
    IReadOnlyList<GrepMatch> Matches,
    int FilesSearched,
    int FilesSkipped,
    bool Truncated,
    string Output = GrepData.ContentOutput,
    IReadOnlyList<GrepFile>? Files = null,
    SearchCoverage? Coverage = null)
{
    /// <summary>The first omitted result's path, if it fits the fixed header allowance. No omitted text is stored.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? FirstOmittedFile { get; init; }

    /// <summary>In content mode, the first omitted match's one-based line number when known.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? FirstOmittedLine { get; init; }

    /// <summary>The result budget ran out before the match or file limit was reached.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool SizeLimited { get; init; }

    /// <summary>The output of the matching lines themselves, the default.</summary>
    public const string ContentOutput = "content";

    /// <summary>The output of the files with a match.</summary>
    public const string FilesOutput = "files";

    /// <summary>The output of how many lines match in each file.</summary>
    public const string CountOutput = "count";
}
