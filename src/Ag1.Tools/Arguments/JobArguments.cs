namespace Ag1.Tools.Arguments;

/// <summary>The arguments of <c>job</c> as the tool host reads them: the model's, with the job the Kernel named (plan revision 51, J2).</summary>
public sealed record JobArguments(string Action, string? Command = null, string? Shell = null, string? Cwd = null, string? JobId = null, int? Bytes = null);
