using System.Text;
using Ag1.Domain.Errors;
using Ag1.Domain.Tools;

namespace Ag1.Tools.Text;

/// <summary>
/// How the <c>shell</c> tool starts an interpreter (design spec P3.4 contract 8): fixed leading arguments
/// that the model cannot change, then the command. Both sides of the pipe derive the argument vector from the
/// same arguments with this code, so what an approver is shown is what runs.
/// </summary>
public static class ShellInvocation
{
    /// <summary>The name of Windows PowerShell 5.1, the default.</summary>
    public const string PowerShell = "powershell";

    /// <summary>The name of PowerShell 7, offered when it is installed (audit T7).</summary>
    public const string Pwsh = "pwsh";

    /// <summary>The name of the command interpreter.</summary>
    public const string Cmd = "cmd";

    /// <summary>The name of the PowerShell drive that is rooted at the workspace.</summary>
    public const string WorkspaceDrive = "ws";

    // A fresh Windows profile can lack command discovery in a contained 5.1 process.
    // Load the two built-in modules by installation path, never by a workspace name.
    private const string WindowsModules = "Import-Module ($PSHOME+'\\Modules\\Microsoft.PowerShell.Management'),($PSHOME+'\\Modules\\Microsoft.PowerShell.Utility') -ErrorAction Stop;";

    private static readonly string[] PowerShellLeading = ["-NoLogo", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command"];
    private static readonly string[] CmdLeading = ["/d", "/s", "/c"];

    /// <summary>The arguments that always precede the command for <paramref name="shell"/>; PowerShell 7 takes those of Windows PowerShell.</summary>
    /// <exception cref="ToolException"><paramref name="shell"/> is not one of the three.</exception>
    public static IReadOnlyList<string> LeadingArguments(string shell) => shell switch
    {
        PowerShell or Pwsh => PowerShellLeading,
        Cmd => CmdLeading,
        _ => throw new ToolException(ErrorCodes.ToolArgumentsInvalid, $"'{shell}' is not a shell this tool can start; the shells are powershell, pwsh and cmd."),
    };

    /// <summary>What a call is told when the shell it names is not among the session's pinned interpreters.</summary>
    public static string Unavailable(string shell) =>
        string.Equals(shell, Pwsh, StringComparison.Ordinal)
            ? "PowerShell 7 (pwsh) is not installed on this machine (it is looked for in Program Files\\PowerShell\\7); use powershell (Windows PowerShell 5.1) or cmd."
            : $"The shell '{shell}' is not available in this session; use powershell or cmd.";

    /// <summary>
    /// The fixed text that precedes the command inside the interpreter's last argument. It is the same for every
    /// call of a shell apart from the working directory, and an approver sees it as part of the command line.
    /// </summary>
    /// <remarks>
    /// Inside a container PowerShell cannot see the root of the drive the workspace is on, so it has no usable
    /// location: every relative path fails and no program can be started. It is therefore given a drive of its
    /// own, <c>ws:</c>, rooted at the workspace, and put into the working directory on it. Its output is set to
    /// UTF-8; without that it is written in the console's legacy code page and loses every character outside it.
    /// Windows PowerShell 5.1 also writes a file with <c>&gt;</c>, <c>&gt;&gt;</c> or <c>Out-File</c> in UTF-16 unless told
    /// otherwise, which the tools and most programs misread, so it is told to write UTF-8 there (audit T7): with a byte order
    /// mark, the only UTF-8 that 5.1 writes; an explicit <c>-Encoding</c> still wins, and <c>Set-Content</c> is left as it is.
    /// PowerShell 7 writes UTF-8 without one already. The command interpreter needs no location, only the code page.
    /// </remarks>
    public static string Bootstrap(string shell, string? cwd)
    {
        if (string.Equals(shell, Cmd, StringComparison.Ordinal))
        {
            // ChildCommand always supplies read-only input. Point just the code-page announcement
            // there, leaving the command's output and errors untouched. Reopening NUL from inside
            // an AppContainer can fail before chcp runs and pollute the tool's captured output.
            return "chcp 65001 >&0 & ";
        }

        // A single-quoted PowerShell string takes every character literally except the quote itself, which is doubled.
        string location = (cwd ?? string.Empty).Replace('/', '\\').Replace("'", "''", StringComparison.Ordinal);
        bool windows = string.Equals(shell, PowerShell, StringComparison.Ordinal);
        return (windows ? WindowsModules : string.Empty)
            + "$null=New-PSDrive -Name " + WorkspaceDrive + " -PSProvider FileSystem -Root ([Environment]::CurrentDirectory);"
            + "Set-Location -LiteralPath '" + WorkspaceDrive + ":\\" + location + "';"
            + "[Console]::OutputEncoding=New-Object Text.UTF8Encoding $false;"
            + (windows ? "$PSDefaultParameterValues['Out-File:Encoding']='utf8';" : string.Empty);
    }

    /// <summary>
    /// Exactly what a call starts (plan revision 29): the interpreter, the whole command line, the working directory
    /// and the time limit. The Host shows and binds it; the tool host derives it again and starts only its command line.
    /// </summary>
    public static CommandBinding Binding(InterpreterIdentity interpreter, string command, string? cwd, int timeoutMs) =>
        new(interpreter, CommandLine(interpreter.Path, interpreter.Shell, command, cwd), cwd, timeoutMs);

    /// <summary>The whole argument vector after the interpreter itself.</summary>
    public static IReadOnlyList<string> Arguments(string shell, string command, string? cwd) => [.. LeadingArguments(shell), Bootstrap(shell, cwd) + command];

    /// <summary>
    /// The command line that starts <paramref name="interpreterPath"/> with that argument vector. PowerShell
    /// reads its arguments the way the C runtime does; the command interpreter instead takes everything after
    /// <c>/c</c> between one pair of quotes, verbatim.
    /// </summary>
    public static string CommandLine(string interpreterPath, string shell, string command, string? cwd)
    {
        var line = new StringBuilder();
        AppendQuoted(line, interpreterPath);
        foreach (string argument in LeadingArguments(shell))
        {
            line.Append(' ').Append(argument);
        }

        line.Append(' ');
        string last = Bootstrap(shell, cwd) + command;
        if (string.Equals(shell, Cmd, StringComparison.Ordinal))
        {
            line.Append('"').Append(last).Append('"');
        }
        else
        {
            AppendQuoted(line, last);
        }

        return line.ToString();
    }

    /// <summary>
    /// Whether the interpreter is started in the workspace root and moves to the working directory itself.
    /// PowerShell is: its drive is rooted where it starts. The command interpreter is started where it works.
    /// </summary>
    public static bool StartsInWorkspaceRoot(string shell) => !string.Equals(shell, Cmd, StringComparison.Ordinal);

    private static void AppendQuoted(StringBuilder line, string argument) => CommandLines.AppendQuoted(line, argument);
}
