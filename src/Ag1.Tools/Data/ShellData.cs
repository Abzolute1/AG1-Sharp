using System.Text.Json.Serialization;

namespace Ag1.Tools.Data;

/// <summary>How a command ended. <c>OutputSha256</c> and <c>OutputBytes</c> cover everything the command wrote; <c>Tail</c> is the end of it.</summary>
/// <param name="Shell">The interpreter, or what ran in its place (a verifier's name, <c>git</c>).</param>
/// <param name="ExitCode">The exit code if the command finished within the limits.</param>
/// <param name="TimedOut">Whether it ran into its time limit.</param>
/// <param name="OutputLimit">Whether it wrote more than one call may.</param>
/// <param name="OutputBytes">How many bytes it wrote.</param>
/// <param name="OutputSha256">The digest of everything it wrote.</param>
/// <param name="Tail">The end of what it wrote.</param>
/// <param name="Note">
/// What the sandbox did to a command that failed, when its output shows it (audit 2026-12-02, T1 and T2): no network for a
/// restore, a program on no granted toolchain, a build node that could not start. Absent otherwise, and in every result
/// written before.
/// </param>
/// <param name="Blocked">
/// What stopped it, when the note says so (2026-12-03): <c>pipe</c>, <c>folders</c>, <c>network</c>, <c>program</c> or
/// <c>process-control</c>. The first four are containment limitations that a run with the user's full rights might get past;
/// <c>process-control</c> is AG1 policy and remains refused. Absent otherwise, and in every result written before.
/// </param>
/// <param name="Missing">
/// For <c>program</c>: the names PowerShell or cmd said they could not find (2026-12-11). The Kernel offers the command again with
/// full rights only when that run would find every one of them. Absent otherwise, and in every result written before.
/// </param>
/// <param name="Kept">
/// Set by the Kernel alone, for the result it shows, when the whole output was kept as an artifact because it is too long for the
/// result (2026-12-11): the output is then not shown here, and the Kernel adds its start, its failure lines and its end. The tool
/// host never sets it; the Kernel removes it from a receipt that carries it.
/// </param>
public sealed record ShellData(
    string Shell,
    int? ExitCode,
    bool TimedOut,
    bool OutputLimit,
    long OutputBytes,
    string OutputSha256,
    string Tail,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Note = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Blocked = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Missing = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Kept = null);
