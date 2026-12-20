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
            ("node", "node --version"),
            ("node-test", "node --test test/basic.test.mjs"),
            ("for", """for /f "delims=" %i in ('call node --version') do @echo %i"""),
            ("prefix", """node -e "require(require('node:path').join(require('node:path').dirname(process.execPath),'node_modules/npm/bin/npm-prefix.js'))" """),
            ("cli", """node -e "const p=require('node:path');const bin=p.join(p.dirname(process.execPath),'node_modules/npm/bin/npm-cli.js');process.argv=[process.execPath,bin,'--version'];require(bin)" """),
            ("prefix-cmd", "node prefix.cjs"),
            ("cmd-version", "npm.cmd --version"),
            ("test", "npm.cmd test --silent"),
            ("pinned", "pinned"),
        ];
        await bench.WriteAsync("prefix.cjs", """
            const path = require('node:path')
            const fs = require('node:fs')
            const mark = tag => fs.appendFileSync('marks.log', tag + '\n')
            const base = path.join(path.dirname(process.execPath), 'node_modules/npm')
            mark('entry')
            const Config = require(path.join(base,'node_modules/@npmcli/config'))
            mark('config')
            const {definitions,flatten,shorthands} = require(path.join(base,'node_modules/@npmcli/config/lib/definitions'))
            mark('definitions')
            const config = new Config({npmPath:base,argv:[],definitions,flatten,shorthands,excludeNpmCwd:false})
            mark('beforeload')
            config.load().then(()=>mark('afterload')).catch(()=>mark('failed'))
            """);
        foreach ((string name, string command) in commands)
        {
            long before = TimeProvider.System.GetTimestamp();
            ToolRun run = command is "pinned" ? await bench.CheckTestAsync(30_000) : await bench.ShellAsync(command, 30_000);
            double elapsed = TimeProvider.System.GetElapsedTime(before).TotalSeconds;
            string tail = run.Text;
            string path = Path.Combine(bench.Root, "marks.log");
            string[] markers = File.Exists(path) ? await File.ReadAllLinesAsync(path, TestContext.Current.CancellationToken) : [];
            string[] known = ["AG1-TOL-005", "EPERM", "EACCES", "npm ERR", "ENOENT", "still running", "timed out", "node.exe", "cmd.exe", "denied", "no network", "npm.cmd", "pass 1", "node:test", "v22.", "node.exe (2)", "cmd.exe (2)", "cmd.exe (3)", "MODULE_NOT_FOUND"];
            string tags = string.Join(',', known.Where(key => tail.Contains(key, StringComparison.OrdinalIgnoreCase)));
            string label = string.Create(CultureInfo.InvariantCulture, $"Launch {name} seconds={elapsed:F1} code={run.ExitCode} status={run.Status} chars={tail.Length} hints={tags} markers={string.Join(',', markers.Where(static value => value is "entry" or "config" or "definitions" or "beforeload" or "afterload" or "failed"))}.");
            results.Add(label);
            TestContext.Current.TestOutputHelper?.WriteLine(label);
        }

        Assert.True(results.All(static line => line.Contains("code=0 ", StringComparison.Ordinal)), string.Join('\n', results));
    }
}
