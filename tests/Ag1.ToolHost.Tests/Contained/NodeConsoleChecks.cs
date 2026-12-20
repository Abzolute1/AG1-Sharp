using System.Globalization;
using Ag1.Domain.Containment;
using Ag1.Security.Windows.Tests.Support;
using Ag1.ToolHost.Tests.Support;
using Ag1.Tools.Data;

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
        foreach (string command in (string[])["node --version", "node --test test/basic.test.mjs", "npm.cmd --version", "npm.cmd test --silent", "pinned"])
        {
            long before = TimeProvider.System.GetTimestamp();
            ToolRun run = command is "pinned" ? await bench.CheckTestAsync(50_000) : await bench.ShellAsync(command, 50_000);
            double elapsed = TimeProvider.System.GetElapsedTime(before).TotalSeconds;
            string tail = run.Data<ShellData>().Tail;
            string[] known = ["AG1-TOL-005", "EPERM", "EACCES", "npm ERR", "ENOENT", "still running", "timed out", "node.exe", "cmd.exe", "denied", "no network", "npm.cmd", "pass 1", "node:test", "v22."];
            string tags = string.Join(',', known.Where(key => tail.Contains(key, StringComparison.OrdinalIgnoreCase)));
            string label = string.Create(CultureInfo.InvariantCulture, $"Launch {command} seconds={elapsed:F1} code={run.ExitCode} status={run.Status} chars={tail.Length} hints={tags}.");
            results.Add(label);
            TestContext.Current.TestOutputHelper?.WriteLine(label);
        }

        Assert.True(results.All(static line => line.Contains("code=0 ", StringComparison.Ordinal)), string.Join('\n', results));
    }
}
