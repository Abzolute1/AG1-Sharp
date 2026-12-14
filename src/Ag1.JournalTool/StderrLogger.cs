using Microsoft.Extensions.Logging;

namespace Ag1.JournalTool;

/// <summary>
/// Writes diagnostics to standard error, so standard output stays machine-readable. Errors are always shown;
/// informational messages only with <c>--verbose</c>.
/// </summary>
internal sealed class StderrLogger : ILogger
{
    private readonly LogLevel _minimum;

    public StderrLogger(bool verbose) => _minimum = verbose ? LogLevel.Information : LogLevel.Error;

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel >= _minimum && logLevel != LogLevel.None;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (IsEnabled(logLevel))
        {
            Console.Error.WriteLine(formatter(state, exception));
        }
    }
}
