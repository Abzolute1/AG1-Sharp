using System.Text.RegularExpressions;
using Ag1.Testing.Journals;
using Ag1.Testing.Manifest;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Tests.Journal;

/// <summary>
/// The test harness's copy of SQLite's own log: installed before SQLite starts in the process, and for an I/O error it
/// names the Win32 error, the call that failed and the file, which a journal that cannot be verified then reports.
/// </summary>
public sealed class SqliteLogTests
{
    [Fact]
    public void An_io_error_is_logged_with_the_windows_layer_s_error_and_the_file()
    {
        Assert.True(SqliteLog.Installed);
        string directory = TestManifest.CreateFolder("ag1s-sqlitelog-");
        try
        {
            string missing = Path.Combine(directory, "no such folder", "journal.db");
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = missing, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());

            SqliteException error = Assert.Throws<SqliteException>(connection.Open);

            Assert.Equal(14, error.SqliteErrorCode);
            string logged = SqliteLog.For(directory);
            Assert.StartsWith("SQLite logged: ", logged, StringComparison.Ordinal);
            // os_win.c:<line>: (<Win32 error>) winOpen(<path>) - <the system's message>
            Assert.Matches(new Regex(@"os_win\.c:[0-9]+: \([0-9]+\) winOpen\([^)]*no such folder", RegexOptions.None, TimeSpan.FromSeconds(1)), logged);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void A_journal_is_told_what_was_logged_for_its_own_directory_and_otherwise_the_latest_lines_labelled()
    {
        string other = TestManifest.CreateFolder("ag1s-sqlitelog-");
        try
        {
            // Something is logged for another directory first.
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.Combine(other, "gone", "journal.db"), Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
            Assert.Throws<SqliteException>(connection.Open);
            Assert.StartsWith("SQLite logged: ", SqliteLog.For(other), StringComparison.Ordinal);

            // Another directory's lines are never told as this journal's; the process's latest lines follow, labelled.
            string unrelated = SqliteLog.For(Path.Combine(Path.GetTempPath(), "ag1s-never-used-" + nameof(SqliteLogTests)));
            Assert.StartsWith("SQLite logged nothing for this journal. Its latest lines in this process, which may be another journal's: ", unrelated, StringComparison.Ordinal);
            Assert.DoesNotContain("SQLite logged: ", unrelated, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(other, recursive: true);
        }
    }
}
