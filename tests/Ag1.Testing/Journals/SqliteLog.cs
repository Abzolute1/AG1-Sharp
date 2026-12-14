using System.Collections.Concurrent;
using System.Globalization;
using SQLitePCL;

namespace Ag1.Testing.Journals;

/// <summary>
/// SQLite's own error log in a test process (<c>SQLITE_CONFIG_LOG</c>), kept so that a journal a test cannot verify
/// can say why. For every I/O error SQLite's Windows layer logs the Win32 error, the call that failed and the file,
/// which the error codes alone do not: SQLITE_IOERR_TRUNCATE (10, extended 1546), seen after a kill in full parallel
/// runs, does not say which file could not be truncated or what held it. Diagnostics only: nothing is retried, and a
/// journal that does not verify still fails its test.
/// </summary>
public static class SqliteLog
{
    // Enough that, in a full parallel run, the lines of other tests do not push out the one that matters.
    private const int Kept = 4096;

    // The most of the process's latest lines told when none names the journal.
    private const int Latest = 8;

    private static readonly ConcurrentQueue<(int Code, string Line)> Lines = new();

    // The callback must stay reachable for as long as SQLite may call it.
    private static readonly delegate_log Callback = OnLog;

    private static readonly int InstallResult = Install();

    /// <summary>
    /// Whether the log is installed: SQLite takes it only before it first initialises in the process, so this is
    /// asked as early as a test journal exists.
    /// </summary>
    public static bool Installed => InstallResult == raw.SQLITE_OK;

    /// <summary>
    /// The kept lines that name <paramref name="directory"/>. When none does, that is said, followed by the process's
    /// latest lines, labelled as possibly another journal's: a path SQLite writes in another form than the
    /// journal's directory would otherwise hide the one line that says what failed (seen 2026-11-18: an
    /// SQLITE_IOERR_TRUNCATE after a kill, with nothing logged under the journal's directory).
    /// </summary>
    public static string For(string directory)
    {
        if (!Installed)
        {
            return string.Create(CultureInfo.InvariantCulture, $"SQLite's log is not installed in this process (sqlite3_config answered {InstallResult}).");
        }

        (int Code, string Line)[] kept = [.. Lines];
        string[] lines = [.. kept.Select(static entry => entry.Line).Where(line => line.Contains(directory, StringComparison.OrdinalIgnoreCase))];
        if (lines.Length > 0)
        {
            return "SQLite logged: " + string.Join(" | ", lines);
        }

        string[] latest = [.. kept.TakeLast(Latest).Select(static entry => entry.Line)];
        return latest.Length == 0
            ? "SQLite logged nothing for this journal, and nothing in this process."
            : "SQLite logged nothing for this journal. Its latest lines in this process, which may be another journal's: " + string.Join(" | ", latest);
    }

    private static int Install()
    {
        Batteries_V2.Init();
        return raw.sqlite3_config_log(Callback, null);
    }

    private static void OnLog(object userData, int errorCode, utf8z message)
    {
        Lines.Enqueue((errorCode, string.Create(CultureInfo.InvariantCulture, $"({errorCode}) {message.utf8_to_string()}")));
        while (Lines.Count > Kept && Lines.TryDequeue(out _))
        {
        }
    }
}
