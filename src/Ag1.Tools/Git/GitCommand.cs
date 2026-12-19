using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Ag1.Domain.Errors;
using Ag1.Domain.Tools;
using Ag1.Tools.Arguments;

namespace Ag1.Tools.Git;

/// <summary>
/// The argument vector of a <c>repo</c> call (design spec P4.4 contract 17; plan revision 49,
/// design notes E1, E3, R1): git's own options that turn off every feature which runs
/// code or reaches the network, then the action, then the path after <c>--</c>. A revision is a hex object name,
/// <c>HEAD</c> or <c>HEAD~n</c>, so no argument the model gives can be read as an option.
/// </summary>
public static partial class GitCommand
{
    /// <summary>The name <c>git.exe</c> is pinned under, as a verifier's program is.</summary>
    public const string PinnedName = "program:git.exe";

    /// <summary>The program asked of the toolchain grants.</summary>
    public const string Program = "git.exe";

    /// <summary>The most output a call keeps: 8 MiB (contract 17).</summary>
    public const long OutputLimitBytes = ToolOutputChunk.MaxCommandBytes;

    /// <summary>The variables git is given (E3): no system or user configuration, no prompt for credentials.</summary>
    public static readonly IReadOnlyDictionary<string, string> Variables = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["GIT_CONFIG_NOSYSTEM"] = "1",
        ["GIT_CONFIG_GLOBAL"] = "NUL",
        ["GIT_TERMINAL_PROMPT"] = "0",
    };

    /// <summary>
    /// Before the action: contract 17's options, and those that keep a repository's own configuration from running a
    /// program to show a file (text conversion, an external diff, a signature check).
    /// </summary>
    private static readonly string[] Global =
    [
        "--no-optional-locks", "--no-pager", "--literal-pathspecs",
        "-c", "core.hooksPath=NUL", "-c", "core.fsmonitor=false", "-c", "core.pager=cat", "-c", "diff.external=", "-c", "protocol.allow=never",
        "-c", "log.showSignature=false", "-c", "color.ui=false",
    ];

    /// <summary>The arguments after the program for <paramref name="call"/>.</summary>
    /// <exception cref="ToolException"><see cref="ErrorCodes.ToolArgumentsInvalid"/>: an action, revision or count outside its form.</exception>
    public static IReadOnlyList<string> Arguments(RepoArguments call)
    {
        List<string> arguments = [.. Global];
        switch (call.Action)
        {
            case "status":
                arguments.AddRange(["status", "--porcelain=v1", "--branch"]);
                break;
            case "diff":
                arguments.AddRange(["diff", "--no-ext-diff", "--no-textconv"]);
                if (call.Staged is true)
                {
                    arguments.Add("--cached");
                }

                break;
            case "log":
                int max = call.Max ?? 20;
                if (max is < 1 or > 200)
                {
                    throw new ToolException(ErrorCodes.ToolArgumentsInvalid, "A log shows 1 to 200 commits.");
                }

                arguments.AddRange(["log", "--no-textconv", string.Create(CultureInfo.InvariantCulture, $"--max-count={max}")]);
                break;
            case "show":
                arguments.AddRange(["show", "--no-ext-diff", "--no-textconv", Revision(call.Rev)]);
                break;
            case "blame":
                if (call.Path is null)
                {
                    throw new ToolException(ErrorCodes.ToolArgumentsInvalid, "A blame names its file.");
                }

                arguments.AddRange(["blame", "--no-textconv"]);
                break;
            default:
                throw new ToolException(ErrorCodes.ToolArgumentsInvalid, "repo's action is status, diff, log, show or blame.");
        }

        // A path is data, never an option: it comes after --, and pathspecs are literal.
        arguments.Add("--");
        if (call.Path is { } path && call.Action is not "show")
        {
            arguments.Add(path);
        }

        return arguments;
    }

    /// <summary>The command line of <paramref name="arguments"/> run by the program at <paramref name="program"/>, each argument quoted.</summary>
    public static string CommandLine(string program, IReadOnlyList<string> arguments)
    {
        var line = new StringBuilder();
        CommandLines.AppendQuoted(line, program);
        foreach (string argument in arguments)
        {
            line.Append(' ');
            CommandLines.AppendQuoted(line, argument);
        }

        return line.ToString();
    }

    /// <summary>A revision of the one form <c>repo</c> takes (E1).</summary>
    /// <exception cref="ToolException"><see cref="ErrorCodes.ToolArgumentsInvalid"/>: any other.</exception>
    public static string Revision(string? rev) =>
        rev is not null && RevisionPattern().IsMatch(rev) && !(rev.StartsWith("HEAD~", StringComparison.Ordinal) && int.Parse(rev.AsSpan(5), CultureInfo.InvariantCulture) > 1_000)
            ? rev
            : throw new ToolException(ErrorCodes.ToolArgumentsInvalid, "A revision is a commit's hex name of 4 to 40 digits, HEAD, or HEAD~n with n at most 1000.");

    [GeneratedRegex("^([0-9a-fA-F]{4,40}|HEAD|HEAD~[0-9]{1,4})$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1_000)]
    private static partial Regex RevisionPattern();
}
