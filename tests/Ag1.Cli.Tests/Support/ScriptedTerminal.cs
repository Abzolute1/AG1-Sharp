using System.Text;
using System.Text.RegularExpressions;
using Ag1.Cli.Terminal;

namespace Ag1.Cli.Tests.Support;

/// <summary>A terminal in memory: what was written is kept, and keys and lines come from the test.</summary>
internal sealed partial class ScriptedTerminal : ITerminal
{
    private const string EnterAlternateScreen = "[?1049h";
    private const string LeaveAlternateScreen = "[?1049l";

    private readonly Lock _gate = new();
    private readonly StringBuilder _output = new();
    private readonly List<string> _errors = [];
    private readonly List<(string Text, TaskCompletionSource Seen)> _waiting = [];
    private Action? _interrupt;

    public bool IsInteractive { get; set; }

    public int Width { get; set; } = 100;

    public int Height { get; set; } = 30;

    /// <summary>Characters typed key by key before any of <see cref="Keys"/>; a carriage return is Enter.</summary>
    public Queue<char> Typed { get; } = new();

    /// <summary>The keys to press, in order; when there are none left, <see cref="DefaultKey"/> is pressed.</summary>
    public Queue<ConsoleKey> Keys { get; } = new();

    public ConsoleKey DefaultKey { get; set; } = ConsoleKey.Spacebar;

    /// <summary>How many keys were asked for.</summary>
    public int KeysRead { get; private set; }

    /// <summary>The lines to type, in order; when there are none left, <see cref="LineFor"/> decides from what is on the screen.</summary>
    public Queue<string?> Lines { get; } = new();

    public Func<string, string?>? LineFor { get; set; }

    /// <summary>Everything written to standard output.</summary>
    public string Output
    {
        get
        {
            lock (_gate)
            {
                return _output.ToString();
            }
        }
    }

    /// <summary>What standard output holds outside the approval screen: what stays when the screen is left.</summary>
    public string MainScreen
    {
        get
        {
            string all = Output;
            var main = new StringBuilder();
            int at = 0;
            while (all.IndexOf(EnterAlternateScreen, at, StringComparison.Ordinal) is var enter and >= 0)
            {
                main.Append(all, at, enter - at);
                int leave = all.IndexOf(LeaveAlternateScreen, enter, StringComparison.Ordinal);
                at = leave < 0 ? all.Length : leave + LeaveAlternateScreen.Length;
            }

            return main.Append(all, at, all.Length - at).ToString();
        }
    }

    /// <summary>
    /// A person at the console who approves every host-control question the Host shows (revision 19, S-P3-28), by
    /// typing the phrase on the screen, and denies every other question.
    /// </summary>
    public static ScriptedTerminal ApprovingHostControl() => new() { IsInteractive = true, LineFor = HostControlPhrase };

    /// <summary>The phrase of the question on the screen when it is a host-control action's; null (deny) for any other.</summary>
    public static string? HostControlPhrase(string screen)
    {
        int asked = screen.LastIndexOf("asks for your approval", StringComparison.Ordinal);
        return asked >= 0 && screen.IndexOf("  action   ", asked, StringComparison.Ordinal) >= 0 ? Phrase().Matches(screen[asked..])[^1].Value : null;
    }

    /// <summary>Every line written to standard error.</summary>
    public IReadOnlyList<string> Errors
    {
        get
        {
            lock (_gate)
            {
                return [.. _errors];
            }
        }
    }

    public void Write(string text)
    {
        lock (_gate)
        {
            _output.Append(text);
            string all = _output.ToString();
            foreach ((string awaited, TaskCompletionSource seen) in _waiting.ToArray())
            {
                if (all.Contains(awaited, StringComparison.Ordinal))
                {
                    seen.TrySetResult();
                }
            }
        }
    }

    /// <summary>Completes when <paramref name="text"/> has been written to standard output; at once if it already has.</summary>
    public Task WrittenAsync(string text)
    {
        var seen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (_output.ToString().Contains(text, StringComparison.Ordinal))
            {
                return Task.CompletedTask;
            }

            _waiting.Add((text, seen));
        }

        return seen.Task.WaitAsync(TestContext.Current.CancellationToken);
    }

    public void WriteError(string text)
    {
        lock (_gate)
        {
            _errors.Add(text);
        }
    }

    public string? ReadLine() => Lines.TryDequeue(out string? line) ? line : LineFor?.Invoke(Output);

    /// <summary>When true, a read that can be withdrawn waits until it is, as a person who does not answer would.</summary>
    public bool WaitsForWithdrawal { get; set; }

    public string? ReadLine(CancellationToken cancellationToken)
    {
        if (WaitsForWithdrawal)
        {
            cancellationToken.WaitHandle.WaitOne();
        }

        return cancellationToken.IsCancellationRequested ? null : ReadLine();
    }

    public ConsoleKeyInfo? ReadKey(CancellationToken cancellationToken)
    {
        if (WaitsForWithdrawal)
        {
            cancellationToken.WaitHandle.WaitOne();
        }

        return cancellationToken.IsCancellationRequested ? null : ReadKey();
    }

    public ConsoleKeyInfo ReadKey()
    {
        KeysRead++;
        if (Typed.TryDequeue(out char typed))
        {
            return new ConsoleKeyInfo(typed, typed == '\r' ? ConsoleKey.Enter : ConsoleKey.A, shift: false, alt: false, control: false);
        }

        ConsoleKey key = Keys.TryDequeue(out ConsoleKey next) ? next : DefaultKey;
        return new ConsoleKeyInfo(' ', key, shift: false, alt: false, control: false);
    }

    public IDisposable OnInterrupt(Action handler)
    {
        _interrupt = handler;
        return new Registration(() => _interrupt = null);
    }

    /// <summary>Presses Ctrl+C.</summary>
    public void Interrupt() => _interrupt?.Invoke();

    private sealed class Registration(Action remove) : IDisposable
    {
        public void Dispose() => remove();
    }

    [GeneratedRegex("approve [0-9a-f]{6}", RegexOptions.None, matchTimeoutMilliseconds: 1_000)]
    private static partial Regex Phrase();
}
