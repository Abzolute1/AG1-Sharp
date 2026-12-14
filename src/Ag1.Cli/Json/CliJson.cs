using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Ag1.Cli.Terminal;

namespace Ag1.Cli.Json;

/// <summary>
/// The <c>--json</c> output of the commands that read a run (2026-12-10): <c>session list</c>, <c>session read</c>, <c>session timeline</c>,
/// <c>usage</c> and <c>context explain</c>. One rule for all of them: a command prints exactly one JSON document, an object on one line,
/// then a line break, and nothing else on stdout; errors and their words go to stderr, and the exit code is the text output's. Every
/// document's first member is <c>version</c>, 1 for these names: a member is only ever added, and a rename or a removal comes with a new
/// version. Names are camel case; a member with no value is left out rather than written as null. Text other than ASCII is written as
/// <c>\uXXXX</c> escapes, so the bytes are the same in every code page.
/// </summary>
internal static class CliJson
{
    /// <summary>The version of every document's member names.</summary>
    public const int Version = 1;

    /// <summary>Writes the document, on one line, as the command's whole stdout.</summary>
    public static void Write<T>(ITerminal terminal, T document, JsonTypeInfo<T> type)
    {
        ArgumentNullException.ThrowIfNull(terminal);
        terminal.Write(JsonSerializer.Serialize(document, type) + "\n");
    }
}
