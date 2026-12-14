using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Ag1.Journal.Storage;

/// <summary>
/// How a SQLite failure is named in the journal's own errors: its primary and extended result codes, so that a
/// failure seen once can be told apart from every other (for example a lock or shared-memory error from a read error).
/// </summary>
internal static class SqliteFailure
{
    /// <summary>The codes of <paramref name="error"/>, for a message: <c>SQLite 10, extended 3850</c>.</summary>
    public static string Codes(SqliteException error) =>
        string.Create(CultureInfo.InvariantCulture, $"SQLite {error.SqliteErrorCode}, extended {error.SqliteExtendedErrorCode}");
}
