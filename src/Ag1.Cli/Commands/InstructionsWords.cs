using System.Globalization;
using Ag1.Cli.Terminal;
using Ag1.Contracts.Ipc;

namespace Ag1.Cli.Commands;

/// <summary>
/// One line on a session's project instructions (2026-12-10), shown when <c>ag1s run</c> starts: which file the model is given and how
/// large it is, how much of it when it is larger than the model is given, or why it is given nothing of it.
/// </summary>
internal static class InstructionsWords
{
    /// <summary>The line for <paramref name="instructions"/>.</summary>
    public static string Line(InstructionsBody instructions)
    {
        ArgumentNullException.ThrowIfNull(instructions);
        string file = Sanitizer.Clean(instructions.File);
        return instructions.Problem is { } problem
            ? $"Project instructions: {file} is not given to the model: {Sanitizer.Clean(problem)}."
            : instructions.SentBytes < instructions.Bytes
                ? string.Create(CultureInfo.InvariantCulture, $"Project instructions: {file}, {instructions.Bytes:N0} bytes; the model is given its first {instructions.SentBytes:N0} and reads the rest when it needs it.")
                : string.Create(CultureInfo.InvariantCulture, $"Project instructions: {file}, {instructions.Bytes:N0} bytes.");
    }
}
