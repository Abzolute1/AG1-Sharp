using System.Text.Json.Serialization;

namespace Ag1.Tools.Data;

/// <summary>
/// What a <c>job</c> call found (plan revision 51, J3 to J5): the job's state, <c>running</c>, <c>exited</c> or
/// <c>lost</c> (not known to this tool host); its process; its exit code once it exited; how much it wrote, and the end of it.
/// </summary>
/// <param name="Action">The call's action.</param>
/// <param name="JobId">The job.</param>
/// <param name="State"><c>running</c>, <c>exited</c>, <c>lost</c> or <c>blocked</c>.</param>
/// <param name="Pid">Its process, while it is known.</param>
/// <param name="ExitCode">Its exit code, once it exited.</param>
/// <param name="OutputBytes">How many bytes it wrote in all.</param>
/// <param name="Tail">The end of what it wrote.</param>
/// <param name="Kept">
/// Set by the Kernel alone, for the result it shows, when the whole output was kept as an artifact with the exit and is longer than the
/// end a call shows (2026-12-11): the output is then not shown here, and the Kernel adds its start, its failure lines and its end.
/// </param>
public sealed record JobData(
    string Action,
    string JobId,
    string State,
    int? Pid,
    int? ExitCode,
    long OutputBytes,
    string Tail,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Kept = null);
