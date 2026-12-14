namespace Ag1.Cli.Terminal;

/// <summary>
/// The terminal as the client uses it. Everything the client shows goes through here, so that a test can stand
/// in for a console and see exactly what a person would.
/// </summary>
/// <remarks>Its <c>Write</c> and <c>WriteError</c> are <see cref="Setup.ISetupOutput"/>'s, which the setup program shares.</remarks>
internal interface ITerminal : Setup.ISetupOutput
{
    /// <summary>Whether both input and output are a real console a person can read and type at.</summary>
    bool IsInteractive { get; }

    /// <summary>The width of the screen in columns.</summary>
    int Width { get; }

    /// <summary>The height of the screen in rows.</summary>
    int Height { get; }

    /// <summary>Reads a line of input; null at the end of input.</summary>
    string? ReadLine();

    /// <summary>Waits for one key without echoing it.</summary>
    ConsoleKeyInfo ReadKey();

    /// <summary>A key, or null once <paramref name="cancellationToken"/> is cancelled (a question that was withdrawn, revision 19).</summary>
    ConsoleKeyInfo? ReadKey(CancellationToken cancellationToken);

    /// <summary>A line, or null once <paramref name="cancellationToken"/> is cancelled.</summary>
    string? ReadLine(CancellationToken cancellationToken);

    /// <summary>Calls <paramref name="handler"/> on every interrupt (Ctrl+C) until the result is disposed, instead of ending the process.</summary>
    IDisposable OnInterrupt(Action handler);
}
