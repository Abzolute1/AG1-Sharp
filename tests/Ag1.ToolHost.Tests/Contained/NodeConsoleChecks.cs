using System.Globalization;
using Ag1.Domain.Containment;
using Ag1.Security.Windows.Tests.Support;
using Ag1.ToolHost.Tests.Support;

namespace Ag1.ToolHost.Tests.Contained;

public sealed class NodeConsoleChecks
{
    [Fact]
    public async Task Observe_launches_from_the_offline_test_installation()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        await using NodeBench bench = await NodeBench.CreateAsync(fixture, NodeBench.Ordinary, ContainmentTier.Write, whole: true);
        await bench.WriteAsync("package.json", """{"name":"fx","version":"1.0.0","scripts":{"test":"node --test test/basic.test.mjs"}}""");
        await bench.WriteAsync("test/basic.test.mjs", "import {test} from 'node:test';test('sum',()=>{});");
        var results = new List<string>();
        (string Label, string Command)[] commands =
        [
            ("module-off", """node -e "console.log(require('node:module').enableCompileCache().status)" """),
            ("cmd-version", "npm.cmd --version"),
            ("cmd-test", "npm.cmd test --silent"),
            ("pinned", "pinned"),
            ("cache-control", """set NODE_DISABLE_COMPILE_CACHE=&& node -e "console.log(require('node:module').enableCompileCache().status)" """),
        ];
        foreach ((string name, string command) in commands)
        {
            long before = TimeProvider.System.GetTimestamp();
            ToolRun run = command is "pinned" ? await bench.CheckTestAsync(18_000) : await bench.ShellAsync(command, 18_000);
            double elapsed = TimeProvider.System.GetElapsedTime(before).TotalSeconds;
            string tail = run.Text;
            string[] known = ["AG1-TOL-005", "EPERM", "EACCES", "npm ERR", "ENOENT", "still running", "timed out", "node.exe", "cmd.exe", "denied", "no network", "npm.cmd", "pass 1", "node:test", "v22.", "node.exe (2)", "cmd.exe (2)", "cmd.exe (3)", "MODULE_NOT_FOUND"];
            string tags = string.Join(',', known.Where(key => tail.Contains(key, StringComparison.OrdinalIgnoreCase)));
            string label = string.Create(CultureInfo.InvariantCulture, $"Launch {name} seconds={elapsed:F1} code={run.ExitCode} status={run.Status} chars={tail.Length} hints={tags}.");
            if (!string.Equals(name, "cache-control", StringComparison.Ordinal))
            {
                results.Add(label);
            }
            TestContext.Current.TestOutputHelper?.WriteLine(label);
        }

        Assert.True(results.All(static line => line.Contains("code=0 ", StringComparison.Ordinal)), string.Join('\n', results));
    }
}
