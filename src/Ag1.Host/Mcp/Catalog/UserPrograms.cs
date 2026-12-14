using System.Text;
using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;

namespace Ag1.Host.Mcp.Catalog;

/// <summary>
/// The owner's own programs, started through the containment launcher in the host-control tier T4 (2026-12-03), each under a session
/// id of its own so that its working folder is its own, and recorded as every launch is.
/// </summary>
internal sealed class UserPrograms(IContainmentLauncher launcher, IIdSource ids) : IUserPrograms
{
    /// <summary>The most of a program's output or errors that is kept.</summary>
    public const int MaxText = 1024 * 1024;

    /// <inheritdoc/>
    public async Task<IUserProgram> StartAsync(WorkspaceId workspace, string executable, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string>? variables, TimeSpan limit, CancellationToken cancellationToken)
    {
        int limitMs = (int)Math.Clamp(limit.TotalMilliseconds, 1, LaunchRequest.MaxTimeoutMs);
        var request = new LaunchRequest(ContainmentTier.HostControl, workspace, SessionId.New(ids), executable, arguments, limitMs, Variables: variables);
        IContainedProcess process = await launcher.LaunchAsync(request, cancellationToken).ConfigureAwait(false);
        return new Started(process);
    }

    /// <summary>
    /// Runs a program to its end: its input written and closed, its output and errors read whole (each at most <see cref="MaxText"/>).
    /// </summary>
    public static async Task<(int Exit, string Output, string Errors)> RunAsync(IUserPrograms programs, WorkspaceId workspace, string executable, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string>? variables, TimeSpan limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(programs);
        IUserProgram program = await programs.StartAsync(workspace, executable, arguments, variables, limit, cancellationToken).ConfigureAwait(false);
        await using (program.ConfigureAwait(false))
        {
            await program.Input.DisposeAsync().ConfigureAwait(false);
            Task<string> output = ReadAsync(program.Output, cancellationToken);
            Task<string> errors = ReadAsync(program.Errors, cancellationToken);
            int exit = await program.Exited.WaitAsync(cancellationToken).ConfigureAwait(false);
            return (exit, await output.ConfigureAwait(false), await errors.ConfigureAwait(false));
        }
    }

    /// <summary>A stream read to its end as UTF-8, at most <see cref="MaxText"/> bytes kept.</summary>
    public static async Task<string> ReadAsync(Stream stream, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var kept = new MemoryStream();
        byte[] buffer = new byte[16 * 1024];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            int room = MaxText - (int)kept.Length;
            if (room > 0)
            {
                await kept.WriteAsync(buffer.AsMemory(0, Math.Min(read, room)), cancellationToken).ConfigureAwait(false);
            }
        }

        return Encoding.UTF8.GetString(kept.GetBuffer(), 0, (int)kept.Length);
    }

    private sealed class Started(IContainedProcess process) : IUserProgram
    {
        public Stream Input => process.StandardInput;

        public Stream Output => process.StandardOutput;

        public Stream Errors => process.StandardError;

        public Task<int> Exited { get; } = ExitOf(process);

        public ValueTask DisposeAsync() => process.DisposeAsync();

        private static async Task<int> ExitOf(IContainedProcess process)
        {
            ContainedExit exit = await process.Completion.ConfigureAwait(false);
            return exit.TimedOut ? -1 : exit.ExitCode;
        }
    }
}
