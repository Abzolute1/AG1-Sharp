using System.Runtime.CompilerServices;
using Ag1.Testing.Journals;

namespace Ag1.Journal.CrashTests.Support;

/// <summary>
/// Installs SQLite's log when this test process loads, before any test can initialise SQLite, so that a journal that
/// cannot be verified after a kill (SQLITE_IOERR_TRUNCATE, 1546) names the file and the Win32 error.
/// </summary>
internal static class SqliteLogSetup
{
    [ModuleInitializer]
    internal static void Install() => _ = SqliteLog.Installed;
}
