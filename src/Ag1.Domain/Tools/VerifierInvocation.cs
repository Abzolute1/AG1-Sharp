using System.Text;

namespace Ag1.Domain.Tools;

/// <summary>
/// What a <c>check</c> runs (P4.4 contract 8; plan revision 40, C3): a verifier's program and argument vector, resolved by
/// the Kernel from the verifier the model named. The Kernel binds it into the action digest; the tool host derives the
/// same command line from the same pinned files and runs only that. A <c>.cmd</c> program runs through the pinned
/// <c>cmd</c>, which reads everything after <c>/c</c> between one pair of quotes.
/// </summary>
/// <param name="Verifier">The verifier's id.</param>
/// <param name="Kind"><c>build</c> or <c>test</c>.</param>
/// <param name="Program">The program's file name; its pin is <c>program:</c> and that name.</param>
/// <param name="Arguments">The argument vector after the program.</param>
/// <param name="WorkingDirectory">Relative to the workspace root; null for the root.</param>
public sealed record VerifierInvocation(string Verifier, string Kind, string Program, IReadOnlyList<string> Arguments, string? WorkingDirectory)
{
    /// <summary>The name a verifier's program is pinned under among the interpreters.</summary>
    public string PinnedName => "program:" + Program;

    /// <summary>Whether the program is a command script, run through <c>cmd</c>.</summary>
    public bool ThroughCmd => Program.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase);

    /// <summary>The binding: the started file, the whole command line, the working directory and the time limit.</summary>
    public CommandBinding Binding(InterpreterIdentity program, InterpreterIdentity? cmd, int timeoutMs)
    {
        var line = new StringBuilder();
        if (ThroughCmd)
        {
            InterpreterIdentity interpreter = cmd ?? throw new ArgumentException("A command script runs through cmd, which is not pinned.", nameof(cmd));
            CommandLines.AppendQuoted(line, interpreter.Path);
            line.Append(" /d /s /c \"");
            AppendCommand(line, program.Path);
            line.Append('"');
            return new CommandBinding(interpreter, line.ToString(), WorkingDirectory, timeoutMs);
        }

        AppendCommand(line, program.Path);
        return new CommandBinding(program, line.ToString(), WorkingDirectory, timeoutMs);
    }

    private void AppendCommand(StringBuilder line, string path)
    {
        CommandLines.AppendQuoted(line, path);
        foreach (string argument in Arguments)
        {
            line.Append(' ');
            CommandLines.AppendQuoted(line, argument);
        }
    }
}
