using Ag1.Domain.Containment;
using Ag1.Security.Windows.Tests.Support;
using Ag1.ToolHost.Tests.Support;
using Ag1.Tools.Data;

namespace Ag1.ToolHost.Tests.Contained;

/// <summary>
/// What an independent review can run (2026-12-10): its shell is the read-only tier, T1. With the stock toolchain Node 22.17.0 in a real
/// read-only container: a CommonJS module is called with <c>node -e</c>, an ES module is loaded with <c>import()</c>, <c>node --test</c>
/// runs the project's tests, and a write into the workspace is refused. The reviewer's instructions are worded from this.
/// </summary>
public sealed class NodeReadOnlyTierTests
{
    private const string Cjs = """
        exports.greet = (name) => `Hello, ${name}!`;
        """;

    private const string Esm = """
        export function title(a, b) { return `${a} ${b}`; }
        export const version = '1.2.3';
        """;

    private const string Test = """
        const test = require('node:test');
        const assert = require('node:assert');
        const { greet } = require('../lib/greet.js');
        test('greets', () => assert.strictEqual(greet('Ada'), 'Hello, Ada!'));
        """;

    [Fact]
    public async Task In_the_read_only_tier_node_calls_a_module_imports_an_es_module_and_runs_node_test_but_cannot_write_the_workspace()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        await using NodeBench bench = await NodeBench.CreateAsync(fixture, NodeBench.Ordinary, ContainmentTier.ReadOnly);
        await bench.WriteAsync("lib/greet.js", Cjs);
        await bench.WriteAsync("lib/title.mjs", Esm);
        await bench.WriteAsync("test/greet.test.js", Test);

        ToolRun call = await bench.ShellAsync("node -e \"console.log(require('./lib/greet.js').greet('Ada'))\"", 60_000);
        ToolRun import = await bench.ShellAsync("node -e \"import('./lib/title.mjs').then(m => console.log(Object.keys(m).join(','), m.title('Ada', 'Lovelace')))\"", 60_000);
        ToolRun tests = await bench.ShellAsync("node --test", 120_000);
        ToolRun write = await bench.ShellAsync("node -e \"require('fs').writeFileSync('lib/new.js', 'x')\"", 60_000);

        foreach ((string name, ToolRun run) in new[] { ("node -e", call), ("import()", import), ("node --test", tests), ("write", write) })
        {
            TestContext.Current.SendDiagnosticMessage("{0}: status {1}, exit {2}\n{3}", name, run.Status, run.ExitCode, run.Data<ShellData>().Tail);
        }

        Assert.True(call.ExitCode == 0, call.Data<ShellData>().Tail);
        Assert.Contains("Hello, Ada!", call.Data<ShellData>().Tail, StringComparison.Ordinal);
        Assert.True(import.ExitCode == 0, import.Data<ShellData>().Tail);
        Assert.Contains("title,version Ada Lovelace", import.Data<ShellData>().Tail, StringComparison.Ordinal);
        Assert.True(tests.ExitCode == 0, tests.Data<ShellData>().Tail);
        Assert.Contains("# pass 1", tests.Data<ShellData>().Tail, StringComparison.Ordinal);
        Assert.NotEqual(0, write.ExitCode);
        Assert.False(File.Exists(Path.Combine(bench.Root, "lib", "new.js")));
    }
}
