using System.Text;
using Windows.Win32;
using Windows.Win32.System.Console;

namespace Ag1.Cli.Terminal;

/// <summary>The real console: UTF-8 output with virtual terminal sequences switched on for the client's own use.</summary>
internal sealed class ConsoleTerminal : ITerminal
{
    private const int FallbackWidth = 100;
    private const int FallbackHeight = 30;
    private const int KeyPollMilliseconds = 20;

    public ConsoleTerminal()
    {
        IsInteractive = !Console.IsInputRedirected && !Console.IsOutputRedirected;
        if (!Console.IsOutputRedirected)
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            EnableVirtualTerminal();
        }
    }

    public bool IsInteractive { get; }

    public int Width => IsInteractive ? Math.Max(40, Console.WindowWidth) : FallbackWidth;

    public int Height => IsInteractive ? Math.Max(10, Console.WindowHeight) : FallbackHeight;

    public void Write(string text) => Console.Out.Write(text);

    public void WriteError(string text) => Console.Error.WriteLine(text);

    public string? ReadLine() => Console.In.ReadLine();

    public ConsoleKeyInfo ReadKey() => Console.ReadKey(intercept: true);

    /// <summary>Waits for a key without blocking a withdrawal: the console is asked whether a key is there, again and again.</summary>
    public ConsoleKeyInfo? ReadKey(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            if (Console.KeyAvailable)
            {
                return Console.ReadKey(intercept: true);
            }

            cancellationToken.WaitHandle.WaitOne(KeyPollMilliseconds);
        }

        return null;
    }

    /// <summary>Reads a line key by key, echoing it, so that a withdrawal can end it.</summary>
    public string? ReadLine(CancellationToken cancellationToken)
    {
        // Input that is not a console has no keys to wait for: it is read as lines, as before.
        if (Console.IsInputRedirected)
        {
            return cancellationToken.IsCancellationRequested ? null : Console.In.ReadLine();
        }

        var line = new StringBuilder();
        while (ReadKey(cancellationToken) is { } key)
        {
            switch (key.Key)
            {
                case ConsoleKey.Enter:
                    Console.Out.Write(Environment.NewLine);
                    return line.ToString();
                case ConsoleKey.Backspace when line.Length > 0:
                    line.Length--;
                    Console.Out.Write("\b \b");
                    break;
                default:
                    if (!char.IsControl(key.KeyChar))
                    {
                        line.Append(key.KeyChar);
                        Console.Out.Write(key.KeyChar);
                    }

                    break;
            }
        }

        return null;
    }

    public IDisposable OnInterrupt(Action handler) => new Interrupt(handler);

    /// <summary>Without this the console prints escape sequences instead of obeying them.</summary>
    private static unsafe void EnableVirtualTerminal()
    {
        var output = PInvoke.GetStdHandle(STD_HANDLE.STD_OUTPUT_HANDLE);
        CONSOLE_MODE mode;
        if (PInvoke.GetConsoleMode(output, &mode))
        {
            PInvoke.SetConsoleMode(output, mode | CONSOLE_MODE.ENABLE_VIRTUAL_TERMINAL_PROCESSING);
        }
    }

    private sealed class Interrupt : IDisposable
    {
        private readonly ConsoleCancelEventHandler _handler;

        public Interrupt(Action handler)
        {
            _handler = (_, pressed) =>
            {
                pressed.Cancel = true;
                handler();
            };
            Console.CancelKeyPress += _handler;
        }

        public void Dispose() => Console.CancelKeyPress -= _handler;
    }
}
