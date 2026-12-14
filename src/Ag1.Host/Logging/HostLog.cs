using System.Globalization;
using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Secrets;

namespace Ag1.Host.Logging;

/// <summary>
/// The Host's log (audit 2026-12-02, P4): one line per thing worth knowing afterwards, in <c>logs\host.log</c> under the data
/// directory, which rolls to <c>host.1.log</c> … <c>host.3.log</c> at 1 MiB, so at most 4 MiB are kept. Every line passes the
/// redactor, and has no line break but the ones the log puts in a stack. What it records is shapes and sizes: error codes,
/// exception types and stacks, request ids and methods, start-up steps and their times. Never a prompt, a tool's output, a
/// file's contents or a secret: callers pass none, and the redactor removes every secret it was told of if one slips in. A
/// log that cannot be written is given up without a word: it never fails the Host.
/// </summary>
internal sealed class HostLog : IDisposable
{
    /// <summary>The size at which the current file rolls over.</summary>
    public const long MaxFileBytes = 1024 * 1024;

    /// <summary>How many rolled files are kept beside the current one.</summary>
    public const int KeptFiles = 3;

    /// <summary>The longest exception message kept, in characters.</summary>
    private const int MaxMessage = 500;

    private readonly Lock _gate = new();
    private readonly Redactor _redactor;
    private readonly TimeProvider _time;
    private readonly long _maxBytes;
    private FileStream? _file;
    private List<byte[]>? _held;
    private bool _disposed;

    private HostLog(string? directory, Redactor redactor, TimeProvider time, long maxBytes)
    {
        Directory = directory;
        _redactor = redactor;
        _time = time;
        _maxBytes = maxBytes;
    }

    /// <summary>A log that writes nothing, for a Host composed without one.</summary>
    public static HostLog None { get; } = new(null, new Redactor(), TimeProvider.System, MaxFileBytes);

    /// <summary>The folder the log is written in; null for <see cref="None"/>.</summary>
    public string? Directory { get; }

    /// <summary>The current file.</summary>
    public string? CurrentFile => Directory is null ? null : Path.Combine(Directory, HostEnvironment.LogFileName);

    /// <summary>Opens the log in <paramref name="directory"/>, creating the folder; lines are added to what is there.</summary>
    public static HostLog Open(string directory, Redactor redactor, TimeProvider time, long maxBytes = MaxFileBytes) => new(directory, redactor, time, maxBytes);

    /// <summary>
    /// A log that holds its lines in memory until <see cref="Begin"/>: a Host that refuses to start creates nothing in its data
    /// directory (P5.4 contract 11), so its start is written only once it has begun to create it.
    /// </summary>
    public static HostLog Held(string directory, Redactor redactor, TimeProvider time) => new(directory, redactor, time, MaxFileBytes) { _held = [] };

    /// <summary>Writes the lines held so far, and every line from now on, to the file.</summary>
    public void Begin()
    {
        byte[][] held;
        lock (_gate)
        {
            held = [.. _held ?? []];
            _held = null;
        }

        foreach (byte[] line in held)
        {
            Append(line);
        }
    }

    /// <summary>Something that happened as it should: a start-up step, a connection.</summary>
    public void Info(string area, string message) => Write("INFO ", area, message, error: null);

    /// <summary>Something a client was refused, or that the Host worked around.</summary>
    public void Warn(string area, string message, Exception? error = null) => Write("WARN ", area, message, error);

    /// <summary>A failure: what the Host was doing and the exception, with its type and stack.</summary>
    public void Error(string area, string message, Exception? error = null) => Write("ERROR", area, message, error);

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _file?.Dispose();
            _file = null;
        }
    }

    private void Write(string level, string area, string message, Exception? error)
    {
        if (Directory is null)
        {
            return;
        }

        var line = new StringBuilder(160);
        line.Append(_time.GetUtcNow().ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture)).Append(' ').Append(level).Append(' ');
        line.Append(OneLine(area)).Append(": ").Append(OneLine(message));
        if (error is not null)
        {
            Describe(line, error);
        }

        line.Append('\n');
        byte[] bytes = Encoding.UTF8.GetBytes(_redactor.Redact(line.ToString()));
        lock (_gate)
        {
            if (_held is { } held)
            {
                held.Add(bytes);
                return;
            }
        }

        Append(bytes);
    }

    private void Append(byte[] bytes)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                FileStream file = _file ??= OpenCurrent();
                if (file.Length > 0 && file.Length + bytes.Length > _maxBytes)
                {
                    file = Roll();
                }

                file.Write(bytes);
                file.Flush();
            }
            catch (Exception unwritable) when (unwritable is IOException or UnauthorizedAccessException)
            {
                // The log is a help, never a condition: a disk that is full or a folder that is gone ends nothing.
                _file?.Dispose();
                _file = null;
            }
        }
    }

    /// <summary>An exception as the log keeps it: its type, its HRESULT, its message redacted and cut, its stack; inner ones likewise.</summary>
    private static void Describe(StringBuilder line, Exception error)
    {
        int depth = 0;
        for (Exception? one = error; one is not null && depth < 4; one = one.InnerException, depth++)
        {
            string said = OneLine(one.Message);
            line.Append(depth == 0 ? " | " : " | caused by ").Append(one.GetType().FullName)
                .Append(" (0x").Append(one.HResult.ToString("X8", CultureInfo.InvariantCulture)).Append("): ")
                .Append(said.Length > MaxMessage ? said[..MaxMessage] + "…" : said);
            if (one is Ag1.Domain.Errors.Ag1Exception { Code: var code })
            {
                line.Append(" [").Append(code.Value).Append(']');
            }

            if (one.StackTrace is { } stack)
            {
                foreach (string frame in stack.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    line.Append("\n    ").Append(OneLine(frame));
                }
            }
        }
    }

    /// <summary>Text with no line break or other control character, so that nothing logged can make a line of its own.</summary>
    private static string OneLine(string text)
    {
        var clean = new StringBuilder(text.Length);
        foreach (char one in text)
        {
            clean.Append(char.IsControl(one) ? ' ' : one);
        }

        return clean.ToString();
    }

    private FileStream OpenCurrent()
    {
        System.IO.Directory.CreateDirectory(Directory!);
        var file = new FileStream(CurrentFile!, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        return file;
    }

    /// <summary>host.log becomes host.1.log, host.1.log becomes host.2.log, and so on; the oldest beyond <see cref="KeptFiles"/> goes.</summary>
    private FileStream Roll()
    {
        _file?.Dispose();
        _file = null;
        string Numbered(int number) => Path.Combine(Directory!, $"host.{number.ToString(CultureInfo.InvariantCulture)}.log");
        File.Delete(Numbered(KeptFiles));
        for (int number = KeptFiles - 1; number >= 1; number--)
        {
            if (File.Exists(Numbered(number)))
            {
                File.Move(Numbered(number), Numbered(number + 1), overwrite: true);
            }
        }

        File.Move(CurrentFile!, Numbered(1), overwrite: true);
        _file = OpenCurrent();
        return _file;
    }
}
