extern alias cli;

using System.IO.Pipes;
using System.Text;
using cli::Ag1.Cli;
using cli::Ag1.Cli.Hosting;
using cli::Ag1.Cli.Terminal;

namespace Ag1.Desktop.UiTests.Parity;

/// <summary>
/// The CLI side of a parity run (AC-6.04, plan revision 96): <c>ag1s</c>'s own code, run in this process as the CLI's tests run it,
/// on the Host's pipe and offline. Its terminal is interactive, so that it is the owner, as the milestone's own test runs it; nothing is
/// typed, and its questions are answered by its script. What it writes is kept for the failure message.
/// </summary>
internal static class CliRun
{
    /// <summary>Runs <c>ag1s</c> with <paramref name="arguments"/> against the Host on <paramref name="pipeName"/>; returns its exit code and what it wrote.</summary>
    public static async Task<(int Exit, string Output)> RunAsync(string pipeName, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        var terminal = new KeptTerminal();
        await using var connector = new PipeTo(pipeName);
        int exit = await CliApp.RunAsync(new CliContext(terminal, connector, Offline: true, "parity", TimeProvider.System), [.. arguments], cancellationToken);
        return (exit, terminal.Text);
    }

    /// <summary>The Host's pipe, and never a Host started.</summary>
    private sealed class PipeTo(string pipeName) : IHostConnector, IAsyncDisposable
    {
        private readonly List<NamedPipeClientStream> _opened = [];

        public async Task<Stream?> ConnectAsync(bool start, CancellationToken cancellationToken)
        {
            var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            _opened.Add(pipe);
            await pipe.ConnectAsync(10_000, cancellationToken);
            return pipe;
        }

        public async ValueTask DisposeAsync()
        {
            foreach (NamedPipeClientStream pipe in _opened)
            {
                await pipe.DisposeAsync();
            }
        }
    }

    /// <summary>A terminal in memory, interactive as a person's is: what is written is kept, and nothing is typed.</summary>
    private sealed class KeptTerminal : ITerminal
    {
        private readonly Lock _gate = new();
        private readonly StringBuilder _text = new();

        public bool IsInteractive => true;

        public int Width => 100;

        public int Height => 30;

        public string Text
        {
            get
            {
                lock (_gate)
                {
                    return _text.ToString();
                }
            }
        }

        public void Write(string text)
        {
            lock (_gate)
            {
                _ = _text.Append(text);
            }
        }

        public void WriteError(string text)
        {
            lock (_gate)
            {
                _ = _text.Append(text).Append('\n');
            }
        }

        public string? ReadLine() => null;

        public string? ReadLine(CancellationToken cancellationToken) => null;

        public ConsoleKeyInfo ReadKey() => new('\0', ConsoleKey.Escape, shift: false, alt: false, control: false);

        public ConsoleKeyInfo? ReadKey(CancellationToken cancellationToken) => null;

        public IDisposable OnInterrupt(Action handler) => new Nothing();

        private sealed class Nothing : IDisposable
        {
            public void Dispose()
            {
            }
        }
    }
}
