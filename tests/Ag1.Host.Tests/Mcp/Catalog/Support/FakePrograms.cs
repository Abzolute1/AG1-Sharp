using System.Text;
using Ag1.Domain.Ids;
using Ag1.Host.Mcp.Catalog;

namespace Ag1.Host.Tests.Mcp.Catalog.Support;

/// <summary>
/// The owner's programs as a test scripts them (2026-12-03), in place of npm, uv, Docker and the GitHub CLI: each start is kept with its
/// arguments and variables and answered by the script, which may write files as the real program would, and may hold the program
/// running until the test ends it.
/// </summary>
internal sealed class FakePrograms : IUserPrograms
{
    private readonly Lock _gate = new();
    private readonly List<Started> _started = [];

    /// <summary>What a start does, from the program and its arguments.</summary>
    public Func<Started, Run> Script { get; set; } = static _ => new Run(0, string.Empty, string.Empty);

    /// <summary>Every start, in order.</summary>
    public IReadOnlyList<Started> Starts
    {
        get
        {
            lock (_gate)
            {
                return [.. _started];
            }
        }
    }

    public Task<IUserProgram> StartAsync(WorkspaceId workspace, string executable, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string>? variables, TimeSpan limit, CancellationToken cancellationToken)
    {
        var started = new Started(workspace, executable, [.. arguments], variables is null ? new Dictionary<string, string>(StringComparer.Ordinal) : new Dictionary<string, string>(variables, StringComparer.Ordinal));
        lock (_gate)
        {
            _started.Add(started);
        }

        Run run = Script(started);
        return Task.FromResult<IUserProgram>(new Program(run));
    }

    /// <summary>One start.</summary>
    internal sealed record Started(WorkspaceId Workspace, string Executable, IReadOnlyList<string> Arguments, IReadOnlyDictionary<string, string> Variables)
    {
        /// <summary>The arguments as one line.</summary>
        public string Line => string.Join(' ', Arguments);
    }

    /// <summary>What a program does: its exit code (or when it exits), what it writes on its output and on its errors.</summary>
    internal sealed record Run(int Exit, string Output, string Errors)
    {
        /// <summary>When set, the program runs until this completes, with its exit code.</summary>
        public Task<int>? Until { get; init; }

        /// <summary>Whether the program was ended by the Host.</summary>
        public TaskCompletionSource Ended { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class Program(Run run) : IUserProgram
    {
        public Stream Input { get; } = new MemoryStream();

        public Stream Output { get; } = new MemoryStream(Encoding.UTF8.GetBytes(run.Output));

        public Stream Errors { get; } = new MemoryStream(Encoding.UTF8.GetBytes(run.Errors));

        public Task<int> Exited { get; } = run.Until ?? Task.FromResult(run.Exit);

        public ValueTask DisposeAsync()
        {
            run.Ended.TrySetResult();
            return ValueTask.CompletedTask;
        }
    }
}
