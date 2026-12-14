using System.Text;
using Ag1.McpFixtureServer;

// ag1s-mcpfixture benign|malicious [options] (plan revision 105, design notes C4): a scripted stdio MCP server
// for the tests. It reads one JSON-RPC message per line on stdin and answers on stdout until stdin ends.
FixtureOptions options;
try
{
    options = FixtureOptions.Parse(args);
}
catch (ArgumentException refused)
{
    // An argument it does not know ends it with exit code 2 and its usage on stderr, never an unhandled exception: Windows'
    // error reporting can hold a crashed process, and a test waiting on its end would wait with it (seen at 8c89475).
    await Console.Error.WriteLineAsync(refused.Message).ConfigureAwait(false);
    return 2;
}

await using Stream output = Console.OpenStandardOutput();
await using Stream errors = Console.OpenStandardError();
using var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
await new FixtureServer(options, output, errors).RunAsync(input).ConfigureAwait(false);
return 0;
