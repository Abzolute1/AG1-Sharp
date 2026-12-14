using System.Runtime.CompilerServices;
using Ag1.Testing.Journals;

namespace Ag1.Journal.Tests.Support;

/// <summary>Installs SQLite's log when this test process loads, before any test can initialise SQLite.</summary>
internal static class SqliteLogSetup
{
    [ModuleInitializer]
    internal static void Install() => _ = SqliteLog.Installed;
}
