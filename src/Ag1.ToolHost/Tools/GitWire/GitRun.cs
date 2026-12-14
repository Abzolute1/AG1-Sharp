using System.Buffers;
using System.Text;
using Ag1.Domain.Errors;
using Ag1.Security.Windows.Launching;
using Ag1.Tools.Git;

namespace Ag1.ToolHost.Tools.GitWire;

/// <summary>
/// One run of the pinned <c>git.exe</c> for <c>gitwire</c> (GitHub stage 2), inside the tool host's container like every <c>repo</c> run:
/// git's own options that turn off hooks, the file-system monitor, pagers, external diffs and every transport, then the command; the
/// variables that keep the system's and the user's configuration out. Its output is kept up to a bound.
/// </summary>
internal sealed class GitRun(string git, string directory)
{
    /// <summary>Before every command: no hooks, no monitor, no pager, no external diff or text conversion, no transport of any kind.</summary>
    private static readonly string[] Global =
    [
        "--no-optional-locks", "--no-pager", "--literal-pathspecs",
        "-c", "core.hooksPath=NUL", "-c", "core.fsmonitor=false", "-c", "core.pager=cat", "-c", "diff.external=", "-c", "protocol.allow=never",
        "-c", "log.showSignature=false", "-c", "color.ui=false", "-c", "advice.detachedHead=false", "-c", "gc.auto=0", "-c", "maintenance.auto=false",
    ];

    /// <summary>Runs git with <paramref name="arguments"/>; its exit code and output, at most <paramref name="most"/> bytes of it.</summary>
    /// <exception cref="ToolException">The output was longer than <paramref name="most"/>.</exception>
    public async Task<(int Exit, byte[] Output)> RunAsync(IReadOnlyList<string> arguments, long most, CancellationToken cancellationToken, string? input = null)
    {
        string line = GitCommand.CommandLine(git, [.. Global, .. arguments]);
        using ChildCommand command = input is null
            ? ChildCommand.Start(git, line, directory, GitCommand.Variables)
            : ChildCommand.Start(git, line, directory, GitCommand.Variables, input);
        await using CancellationTokenRegistration stop = cancellationToken.Register(command.Terminate);
        var kept = new ArrayBufferWriter<byte>();
        byte[] chunk = new byte[64 * 1024];
        int read;
        while ((read = await command.Output.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (kept.WrittenCount + read > most)
            {
                command.Terminate();
                throw new ToolException(ErrorCodes.GitHubGitFailed, $"git said more than {most / (1024 * 1024)} MiB for '{arguments[0]}'; nothing was done with it.");
            }

            kept.Write(chunk.AsSpan(0, read));
        }

        await command.WaitForExitAsync().ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return (command.ExitCode(), kept.WrittenSpan.ToArray());
    }

    /// <summary>Runs git and answers its output as text, trimmed; a failure is thrown with what git said.</summary>
    /// <exception cref="ToolException">git failed.</exception>
    public async Task<string> TextAsync(IReadOnlyList<string> arguments, string failed, CancellationToken cancellationToken, string? input = null)
    {
        (int exit, byte[] output) = await RunAsync(arguments, 4 * 1024 * 1024, cancellationToken, input).ConfigureAwait(false);
        string text = Encoding.UTF8.GetString(output).Trim();
        return exit == 0 ? text : throw new ToolException(ErrorCodes.GitHubGitFailed, failed + (text.Length == 0 ? string.Empty : " git said: " + Last(text)));
    }

    /// <summary>The last lines of what git said, at most 600 characters.</summary>
    public static string Last(string text) => text.Length <= 600 ? text : string.Concat("…", text.AsSpan(text.Length - 600));
}
