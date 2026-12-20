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
        await WriteProbeAsync(bench);
        (string Label, string Command)[] commands =
        [
            ("profile", "node trace.cjs"),
            ("output-file", "node trace.cjs > version.txt 2>&1"),
            ("title", """node -e "process.title='npm';console.log(process.title)" """),
            ("streams", """node -e "process.stderr.write('',()=>process.stdout.write('',()=>process.exit(0)))" """),
            ("color", """node -e "import(require('node:url').pathToFileURL(require('node:path').join(require('node:path').dirname(process.execPath),'node_modules/npm/node_modules/chalk/source/index.js'))).then(()=>console.log('ok'))" """),
            ("quiet", "set NO_COLOR=1&& set npm_config_progress=false&& npm.cmd --version"),
            ("cmd-version", "npm.cmd --version"),
            ("pinned", "pinned"),
        ];
        foreach ((string name, string command) in commands)
        {
            string path = Path.Combine(bench.Root, "marks.log");
            File.Delete(path);
            long before = TimeProvider.System.GetTimestamp();
            ToolRun run = command is "pinned" ? await bench.CheckTestAsync(18_000) : await bench.ShellAsync(command, 18_000);
            double elapsed = TimeProvider.System.GetElapsedTime(before).TotalSeconds;
            string tail = run.Text;
            string[] markers = File.Exists(path) ? await File.ReadAllLinesAsync(path, TestContext.Current.CancellationToken) : [];
            string[] known = ["AG1-TOL-005", "EPERM", "EACCES", "npm ERR", "ENOENT", "still running", "timed out", "node.exe", "cmd.exe", "denied", "no network", "npm.cmd", "pass 1", "node:test", "v22.", "node.exe (2)", "cmd.exe (2)", "cmd.exe (3)", "MODULE_NOT_FOUND"];
            string tags = string.Join(',', known.Where(key => tail.Contains(key, StringComparison.OrdinalIgnoreCase)));
            string label = string.Create(CultureInfo.InvariantCulture, $"Launch {name} seconds={elapsed:F1} code={run.ExitCode} status={run.Status} chars={tail.Length} hints={tags} markers={string.Join(',', markers.Where(static value => value is "entered" or "title" or "graceful" or "requireNpm" or "newNpm" or "constructed" or "load" or "which" or "config" or "display" or "import" or "colors" or "version" or "exit" or "finished"))}.");
            results.Add(label);
            TestContext.Current.TestOutputHelper?.WriteLine(label);
        }

        Assert.True(results.All(static line => line.Contains("code=0 ", StringComparison.Ordinal)), string.Join('\n', results));
    }

    private static Task WriteProbeAsync(NodeBench bench) =>
        bench.WriteAsync("trace.cjs", """
            const path = require('node:path')
            const fs = require('node:fs')
            const mark = tag => fs.appendFileSync('marks.log', tag + '\n')
            const base = path.join(path.dirname(process.execPath), 'node_modules/npm')
            mark('entered')
            const Module = require('node:module')
            const compile = Module.prototype._compile
            Module.prototype._compile = function(src, filename, ...args) {
              if (filename === path.join(base,'lib','cli','entry.js')) {
                for (const [a,b] of [["process.title =", "title"],["require('graceful-fs')","graceful"],["const Npm =", "requireNpm"],["const npm =","newNpm"],["exitHandler.setNpm","constructed"],["const { exec, command, args }", "load"],["return exitHandler.exit()","exit"]])
                  src = src.replace(a, 'global.__stage("'+b+'"); '+a)
              }
              if (filename === path.join(base,'lib','npm.js')) {
                for (const [a,b] of [["await time.start('npm:load:whichnode'", "which"],["await time.start('npm:load:configload'", "config"],["await this.#display.load(", "display"],["output.standard(this.version)", "version"]])
                  src=src.replace(a, 'global.__stage("'+b+'"); '+a)
              }
              if (filename === path.join(base,'lib','utils','display.js')) {
                src=src.replace('const [{ Chalk }', 'global.__stage("import"); const [{ Chalk }')
                src=src.replace('this.#noColorChalk =', 'global.__stage("colors"); this.#noColorChalk =')
              }
              return compile.call(this,src,filename,...args)
            }
            global.__stage=mark
            process.on('exit',()=>mark('finished'))
            const cli=path.join(base,'bin','npm-cli.js')
            process.argv=[process.execPath,cli,'--version']
            require(cli)
            """);
}
