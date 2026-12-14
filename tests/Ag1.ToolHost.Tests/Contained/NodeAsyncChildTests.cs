using System.Text.RegularExpressions;
using Ag1.Domain.Containment;
using Ag1.Security.Windows.Tests.Support;
using Ag1.ToolHost.Tests.Support;
using Ag1.ToolHost.Tools;
using Ag1.Tools.Data;

namespace Ag1.ToolHost.Tests.Contained;

/// <summary>
/// 2026-12-10, a multi-hour run: a project whose fixed <c>npm test</c> was <c>node --test</c> could never pass its check in the
/// sandbox, since the Node of the toolchain (libuv 1.51.0) cannot give a child a pipe there and the preload refused every
/// asynchronous child; and where a filter or a redirection hid the refusal, the model was told nothing. Here with the stock Node in
/// a real write-tier container: the asynchronous forms run their child with files in place of pipes and answer exactly as the same
/// node.exe does outside a container, what still cannot be honoured is refused at once, and the tool host learns of a refusal from
/// a file of its own, not from the output.
/// </summary>
public sealed partial class NodeAsyncChildTests
{
    /// <summary>Every asynchronous form, one after another, each printed as one JSON line so that two runs can be compared exactly.</summary>
    private const string Async = """
        'use strict';
        const cp = require('child_process');
        const crypto = require('crypto');
        const fs = require('fs');
        const node = process.execPath;
        const echo = 'let d="";process.stdin.on("data",c=>d+=c).on("end",()=>process.stdout.write("["+d+"]"))';
        const wait = 'setTimeout(()=>{},5000)';

        function watch(name, child, more) {
          return new Promise(resolve => {
            const events = [];
            const hash = crypto.createHash('sha256');
            let bytes = 0, text = '', err = '';
            child.on('spawn', () => events.push('spawn'));
            child.on('error', e => events.push('error ' + e.code));
            child.on('exit', (code, signal) => events.push('exit ' + code + ' ' + signal));
            if (child.stdout) child.stdout.on('data', d => { hash.update(d); bytes += d.length; if (bytes <= 256) text += d; });
            if (child.stderr) child.stderr.on('data', d => { err += d; });
            child.on('close', (code, signal) => {
              events.push('close ' + code + ' ' + signal);
              console.log(name, JSON.stringify({ events, bytes, sha: hash.digest('hex').slice(0, 16), text: bytes <= 256 ? text : '', err, killed: child.killed, ...(more ? more() : {}) }));
              resolve();
            });
          });
        }

        function callback(name, run) {
          return new Promise(resolve => run((error, stdout, stderr) => {
            const e = error && { message: error.message, code: error.code, killed: error.killed, signal: error.signal, errno: error.errno, syscall: error.syscall, path: error.path, spawnargs: error.spawnargs, cmd: error.cmd };
            const shown = Buffer.isBuffer(stdout) ? 'buffer ' + stdout.toString('hex') : stdout.length > 256 ? 'length ' + stdout.length : stdout;
            console.log(name, JSON.stringify({ error: e, stdout: shown, stderr: String(stderr) }));
            resolve();
          }));
        }

        const scenarios = [
          () => watch('big', cp.spawn(node, ['-e', 'const b=Buffer.alloc(1<<20,97);for(let i=0;i<5;i++)process.stdout.write(b);process.stderr.write("err");process.exitCode=3'])),
          () => { const c = cp.spawn(node, ['-e', 'process.stdout.write(Buffer.from([0x68,0xc3]));setTimeout(()=>process.stdout.write(Buffer.from([0xa9,0x21])),100)']); c.stdout.setEncoding('utf8'); return watch('utf8', c, () => ({ encoding: c.stdout.readableEncoding })); },
          () => watch('stdin-unwritten', cp.spawn(node, ['-e', 'process.stdout.write("no input")'])),
          () => { const c = cp.spawn(node, ['-e', echo]); c.stdin.write('hel'); c.stdin.end('lo'); return watch('stdin-same-turn', c); },
          () => { const c = cp.spawn(node, ['-e', echo]); c.stdin.write('a'); setTimeout(() => c.stdin.end('b'), 100); return watch('stdin-end-later', c); },
          () => watch('stdin-ignore', cp.spawn(node, ['-e', echo], { stdio: ['ignore', 'pipe', 'pipe'] })),
          () => { fs.writeFileSync('input.txt', 'from file'); const fd = fs.openSync('input.txt', 'r'); const c = cp.spawn(node, ['-e', echo], { stdio: [fd, 'pipe', 'pipe'] }); fs.closeSync(fd); return watch('stdin-file', c); },
          () => watch('stdin-inherit', cp.spawn(node, ['-e', 'process.stdout.write("inherit")'], { stdio: ['inherit', 'pipe', 'pipe'] })),
          () => { const c = cp.spawn(node, ['-e', wait]); let returned; c.on('spawn', () => { returned = c.kill(); }); return watch('kill', c, () => ({ returned })); },
          () => { const c = cp.spawn(node, ['-e', wait]); const returned = c.kill(); return watch('kill-at-once', c, () => ({ returned })); },
          () => { const a = new AbortController(); const c = cp.spawn(node, ['-e', wait], { signal: a.signal }); c.on('spawn', () => a.abort()); return watch('abort', c); },
          () => watch('spawn-missing', cp.spawn('ag1s-no-such-program', ['a'])),
          () => callback('execFile-exit', cb => cp.execFile(node, ['-e', 'process.stdout.write("out");process.stderr.write("err");process.exit(4)'], cb)),
          () => callback('execFile-buffer', cb => cp.execFile(node, ['-p', '"x"'], { encoding: 'buffer' }, cb)),
          () => callback('execFile-missing', cb => cp.execFile('ag1s-no-such-program', ['a'], cb)),
          () => callback('exec-maxBuffer', cb => cp.exec(`node -e "process.stdout.write('x'.repeat(2000))"`, { maxBuffer: 1000 }, cb)),
          () => callback('exec-timeout', cb => cp.exec(`node -e "const p=process.ppid;setInterval(()=>{try{process.kill(p,0)}catch(e){if(e.code==='ESRCH')process.exit()}},20);setTimeout(()=>process.exit(),3000)"`, { timeout: 300 }, cb)),
          () => callback('exec-exit', cb => cp.exec('echo good& exit 3', cb)),
        ];

        (async () => { for (const run of scenarios) await run(); })();
        """;

    /// <summary>What still needs a real pipe, each refused at once; and a write to a child's input after it started.</summary>
    private const string Refusals = """
        if (process.argv[2] === 'x') {
          process.exit(0);
        }
        const cp = require('child_process');
        const node = process.execPath;
        const tries = {
          fork: () => cp.fork(__filename, ['x']),
          ipc: () => cp.spawn(node, ['-e', '1'], { stdio: ['pipe', 'pipe', 'pipe', 'ipc'] }),
          fd3: () => cp.spawn(node, ['-e', '1'], { stdio: ['pipe', 'pipe', 'pipe', 'pipe'] }),
          detached: () => cp.spawn(node, ['-e', '1'], { detached: true }),
        };
        for (const [name, start] of Object.entries(tries)) {
          try { start(); console.log(name, 'started'); } catch (e) { console.log(name, e.code); }
        }
        const late = cp.spawn(node, ['-e', 'setTimeout(()=>{},5000)']);
        late.stdin.on('error', e => { console.log('late write', e.code); late.kill(); });
        late.on('spawn', () => late.stdin.write('late'));
        late.on('close', (code, signal) => console.log('late closed', code, signal));
        """;

    /// <summary>An exchange over the child's input: a write, then the child's answer, then the end.</summary>
    private const string Interactive = """
        const cp = require('child_process');
        const c = cp.spawn(process.execPath, ['-e', 'process.stdin.once("data", d => { process.stdout.write("got " + d); process.exit(0); })']);
        c.stdin.write('q');
        c.stdout.on('data', d => { console.log(String(d)); c.stdin.end(); });
        c.on('error', e => console.log('interactive', e.code));
        c.on('close', (code, signal) => console.log('interactive closed', code, signal));
        """;

    /// <summary>A service's client: an interval keeps the loop alive, a request is written at once and never ended.</summary>
    private const string Service = """
        const cp = require('child_process');
        const started = Date.now();
        const keep = setInterval(() => {}, 50);
        const c = cp.spawn(process.execPath, ['-e', 'process.stdin.once("data", d => { process.stdout.write("pong"); process.exit(0); })'], { stdio: ['pipe', 'pipe', 'inherit'] });
        c.stdin.write('ping\n');
        c.stdout.on('data', d => console.log('answered', String(d)));
        c.on('error', e => { console.log('service', e.code, /never started/.test(e.message), Date.now() - started < 5000); clearInterval(keep); });
        c.on('close', (code, signal) => { console.log('service closed', code, signal); clearInterval(keep); });
        """;

    /// <summary>Input written in two parts with 200 ms of the caller's own work between them, then ended.</summary>
    private const string Parts = """
        const cp = require('child_process');
        const c = cp.spawn(process.execPath, ['-e', 'let d="";process.stdin.on("data",x=>d+=x).on("end",()=>{process.stdout.write("["+d+"]");process.stdout.write("z".repeat(100000))})']);
        let bytes = 0, head = '';
        c.stdout.on('data', d => { bytes += d.length; if (head.length < 20) head += String(d).slice(0, 20); });
        c.stdin.write('first ');
        setTimeout(() => { c.stdin.write('second'); c.stdin.end(); }, 200);
        c.on('close', (code, signal) => console.log('parts', code, signal, bytes, head.slice(0, 15)));
        """;

    /// <summary>cmd.exe given a file by Node, with and without a redirection in its command.</summary>
    private const string Lost = """
        const cp = require('child_process');
        cp.exec('echo bad 1>&2 & exit 3', e => {
          console.log('lost', e && e.code);
          cp.exec('echo good& exit 3', (e, stdout) => console.log('control', e && e.code, JSON.stringify(stdout)));
        });
        """;

    private const string PassTest = """
        import test from 'node:test';
        import assert from 'node:assert/strict';
        test('adds', () => { assert.equal(1 + 1, 2); });
        test('logs', () => { console.log('a line from the test'); });
        """;

    private const string FailTest = """
        import test from 'node:test';
        import assert from 'node:assert/strict';
        test('passes', () => {});
        test('fails', () => { assert.equal(1 + 1, 3); });
        """;

    private const string SyntaxTest = "import test from 'node:test';\ntest('never runs', () => {\n";

    private const string Package = """{"name":"bench","version":"1.0.0","private":true,"scripts":{"test":"node --test test/*.test.mjs"}}""";

    [Fact]
    public async Task Spawn_exec_and_execFile_with_piped_output_answer_in_the_sandbox_exactly_as_the_same_node_outside_it()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        await using NodeBench bench = await NodeBench.CreateAsync(fixture, NodeBench.Ordinary, ContainmentTier.Write);
        await bench.WriteAsync("async.js", Async);

        ToolRun contained = await bench.ShellAsync("node async.js", 120_000);
        string outside = await bench.OutsideAsync("async.js");

        ShellData data = contained.Data<ShellData>();
        Assert.True(contained.ExitCode == 0, data.Tail);
        Assert.Equal(Lines(outside), Lines(data.Tail));
        Has("""big {"events":["spawn","exit 3 null","close 3 null"],"bytes":5242880,""", data.Tail);
        Has("\"err\":\"err\"", data.Tail);
        Has("""utf8 {"events":["spawn","exit 0 null","close 0 null"],"bytes":3,"sha":""", data.Tail);
        Has("\"text\":\"hé!\"", data.Tail);
        Has("\"text\":\"[hello]\"", data.Tail);
        Has("\"text\":\"[ab]\"", data.Tail);
        Has("\"text\":\"[from file]\"", data.Tail);
        Has("""kill {"events":["spawn","exit null SIGTERM","close null SIGTERM"],""", data.Tail);
        Has("""kill-at-once {"events":["spawn","exit null SIGTERM","close null SIGTERM"],""", data.Tail);
        Has("""abort {"events":["error ABORT_ERR","spawn","exit null SIGTERM","close null SIGTERM"],""", data.Tail);
        Has("""spawn-missing {"events":["error ENOENT","close -4058 null"],""", data.Tail);
        Has("\"code\":\"ERR_CHILD_PROCESS_STDIO_MAXBUFFER\"", data.Tail);
        Has("\"killed\":true,\"signal\":\"SIGTERM\"", data.Tail);
        Assert.Equal((null, null), (data.Blocked, data.Note));
    }

    [Fact]
    public async Task Node_test_over_a_passing_a_failing_and_a_broken_file_reports_in_the_sandbox_what_it_reports_outside()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        await using NodeBench bench = await NodeBench.CreateAsync(fixture, NodeBench.Ordinary, ContainmentTier.Write, whole: true);
        await WriteProjectAsync(bench);

        ToolRun test = await bench.ShellAsync("node --test test/*.test.mjs", 120_000);
        ToolRun npm = await bench.ShellAsync("npm test", 120_000);
        ToolRun check = await bench.CheckTestAsync(300_000);
        (int exitCode, string outside) = await bench.OutsideRunAsync("--test", "test/*.test.mjs");

        string tail = test.Data<ShellData>().Tail;
        Assert.Equal(1, exitCode);
        Assert.True(test.ExitCode == 1, tail);
        Assert.Equal(Deterministic(outside), Deterministic(tail));
        Assert.Equal(["# tests 5", "# suites 0", "# pass 3", "# fail 2", "# cancelled 0", "# skipped 0", "# todo 0"], Summary(tail), StringComparer.Ordinal);
        Has("- fails", tail);
        Has("SyntaxError", tail);
        foreach (ToolRun run in (ToolRun[])[npm, check])
        {
            ShellData data = run.Data<ShellData>();
            Assert.True(run.ExitCode == 1, data.Tail);
            Assert.Equal(Tap(outside), Tap(data.Tail));
            Assert.Equal((null, null), (data.Blocked, data.Note));
        }

        // Without the failing and the broken file the goal's required check passes.
        File.Delete(Path.Combine(bench.Root, "test", "fail.test.mjs"));
        File.Delete(Path.Combine(bench.Root, "test", "syntax.test.mjs"));
        ToolRun passed = await bench.CheckTestAsync(300_000);
        Assert.True(passed.ExitCode == 0, passed.Data<ShellData>().Tail);
        Has("# pass 2", passed.Data<ShellData>().Tail);
        Has("# fail 0", passed.Data<ShellData>().Tail);
    }

    [Fact]
    public async Task What_still_needs_a_real_pipe_is_refused_at_once_and_an_exchange_over_stdin_is_refused_rather_than_left_hanging()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        await using NodeBench bench = await NodeBench.CreateAsync(fixture, NodeBench.Ordinary, ContainmentTier.Write);
        await bench.WriteAsync("refusals.js", Refusals);
        await bench.WriteAsync("interactive.js", Interactive);
        await bench.WriteAsync("lost.js", Lost);

        ToolRun refusals = await bench.ShellAsync("node refusals.js", 60_000);
        ToolRun interactive = await bench.ShellAsync("node interactive.js", 60_000);
        ToolRun lost = await bench.ShellAsync("node lost.js", 60_000);
        string interactiveOutside = await bench.OutsideAsync("interactive.js");
        string lostOutside = await bench.OutsideAsync("lost.js");

        string refused = refusals.Data<ShellData>().Tail;
        Assert.True(refusals.ExitCode == 0, refused);
        Assert.Equal(["fork ERR_AG1S_SANDBOX_PIPE", "ipc ERR_AG1S_SANDBOX_PIPE", "fd3 ERR_AG1S_SANDBOX_PIPE", "detached ERR_AG1S_SANDBOX_PIPE", "late write ERR_AG1S_SANDBOX_PIPE", "late closed null SIGTERM"], Lines(refused));
        Assert.Equal(["got q", "interactive closed 0 null"], Lines(interactiveOutside));
        Assert.Equal(["interactive ERR_AG1S_SANDBOX_PIPE", "interactive closed null null"], Lines(interactive.Data<ShellData>().Tail));
        Assert.Equal(["lost 3", "control 3 \"good\\r\\n\""], Lines(lostOutside));
        Assert.Equal(["lost ERR_AG1S_SANDBOX_PIPE", "control 3 \"good\\r\\n\""], Lines(lost.Data<ShellData>().Tail));

        // Each ended with 0: the model is told, and nothing is offered again with full rights.
        Assert.Equal((null, SandboxHints.NodeHiddenNote), (refusals.Data<ShellData>().Blocked, refusals.Data<ShellData>().Note));
        Assert.Equal((null, SandboxHints.NodeHiddenNote), (interactive.Data<ShellData>().Blocked, interactive.Data<ShellData>().Note));
        Assert.Equal((null, SandboxHints.NodeHiddenNote + SandboxHints.NodeLostNote), (lost.Data<ShellData>().Blocked, lost.Data<ShellData>().Note));
    }

    [Fact]
    public async Task Input_written_and_not_ended_is_refused_after_a_quiet_second_even_while_the_loop_is_kept_alive()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        await using NodeBench bench = await NodeBench.CreateAsync(fixture, NodeBench.Ordinary, ContainmentTier.Write);
        await bench.WriteAsync("service.js", Service);
        await bench.WriteAsync("parts.js", Parts);

        ToolRun service = await bench.ShellAsync("node service.js", 60_000);
        ToolRun parts = await bench.ShellAsync("node parts.js", 60_000);
        string serviceOutside = await bench.OutsideAsync("service.js");
        string partsOutside = await bench.OutsideAsync("parts.js");

        // Outside, the child answers; here it was never started, and the caller hears so within seconds, not at the time limit.
        ShellData data = service.Data<ShellData>();
        Assert.Equal(["answered pong", "service closed 0 null"], Lines(serviceOutside));
        Assert.Equal((Ag1.Domain.Tools.ToolStatus.Succeeded, 0), (service.Status, service.ExitCode));
        Assert.Equal(["service ERR_AG1S_SANDBOX_PIPE true true", "service closed null null"], Lines(data.Tail));
        // The refusal was printed by the caller with its code only, and is known from the command's own file.
        Assert.DoesNotContain(NodeSandbox.Marker, data.Tail, StringComparison.Ordinal);
        Assert.Equal((null, SandboxHints.NodeHiddenNote), (data.Blocked, data.Note));

        // Written in two parts with the caller's own work between them, then ended: the child's whole output, as outside.
        Assert.True(parts.ExitCode == 0, parts.Data<ShellData>().Tail);
        Assert.Equal(["parts 0 null 100014 [first second]z"], Lines(partsOutside));
        Assert.Equal(Lines(partsOutside), Lines(parts.Data<ShellData>().Tail));
        Assert.Equal((null, null), (parts.Data<ShellData>().Blocked, parts.Data<ShellData>().Note));
    }

    [Fact]
    public async Task A_refusal_the_output_does_not_show_is_known_from_the_tool_hosts_own_file()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        await using NodeBench bench = await NodeBench.CreateAsync(fixture, NodeBench.Ordinary, ContainmentTier.Write);
        await bench.WriteAsync("fork.js", NodeChildProcessTests.Fork);

        // As the run's model wrote them: the failure filtered away, or redirected into a file, and the command ending with 0.
        ToolRun filtered = await bench.ShellAsync("node fork.js 2>&1 | Select-Object -Last 1; \"exit=$LASTEXITCODE\"", 60_000, "powershell");
        ToolRun redirected = await bench.ShellAsync("node fork.js > out.txt 2>&1 & echo exit=%ERRORLEVEL%", 60_000);
        // The same with the failure kept in the exit code, and nothing of it in the output.
        ToolRun failed = await bench.ShellAsync("node fork.js > out.txt 2>&1", 60_000);
        ToolRun clean = await bench.ShellAsync("node -e \"require('child_process').execFileSync(process.execPath, ['-p', '1'])\"", 60_000);

        foreach (ToolRun hidden in (ToolRun[])[filtered, redirected])
        {
            ShellData data = hidden.Data<ShellData>();
            Assert.True(hidden.ExitCode == 0, data.Tail);
            Assert.DoesNotContain(NodeSandbox.Marker, data.Tail, StringComparison.Ordinal);
            Assert.Equal((null, SandboxHints.NodeHiddenNote), (data.Blocked, data.Note));
            Assert.Contains("note: " + SandboxHints.NodeHiddenNote, hidden.Text, StringComparison.Ordinal);
        }

        Assert.Contains(NodeSandbox.Marker, await File.ReadAllTextAsync(Path.Combine(bench.Root, "out.txt"), TestContext.Current.CancellationToken), StringComparison.Ordinal);
        Assert.True(failed.ExitCode == 1, failed.Data<ShellData>().Tail);
        Assert.Equal((SandboxHints.Pipe, SandboxHints.NodeNote), (failed.Data<ShellData>().Blocked, failed.Data<ShellData>().Note));

        // A later command that refused nothing is told nothing: the file is read and cleared around each command.
        Assert.True(clean.ExitCode == 0, clean.Data<ShellData>().Tail);
        Assert.Equal((null, null), (clean.Data<ShellData>().Blocked, clean.Data<ShellData>().Note));
    }

    private static async Task WriteProjectAsync(NodeBench bench)
    {
        await bench.WriteAsync("package.json", Package);
        await bench.WriteAsync(Path.Combine("test", "pass.test.mjs"), PassTest);
        await bench.WriteAsync(Path.Combine("test", "fail.test.mjs"), FailTest);
        await bench.WriteAsync(Path.Combine("test", "syntax.test.mjs"), SyntaxTest);
    }

    private static void Has(string expected, string text) => Assert.True(text.Contains(expected, StringComparison.Ordinal), $"Not found: {expected}\nin:\n{text}");

    private static string[] Lines(string text) =>
        [.. text.Split('\n').Select(static line => line.TrimEnd('\r')).Where(static line => line.Length > 0)];

    /// <summary>The test runner's output but for the times it measured.</summary>
    private static string[] Deterministic(string text) => [.. Lines(text).Where(static line => !line.Contains("duration_ms", StringComparison.Ordinal))];

    /// <summary>The runner's top-level results and totals, which npm and the check print around.</summary>
    private static string[] Tap(string text) => [.. Lines(text).Where(static line => TapLine().IsMatch(line) && !line.Contains("duration_ms", StringComparison.Ordinal))];

    private static string[] Summary(string text) => [.. Lines(text).Where(static line => SummaryLine().IsMatch(line))];

    [GeneratedRegex(@"^(ok \d|not ok \d|# (tests|suites|pass|fail|cancelled|skipped|todo) )", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 2_000)]
    private static partial Regex TapLine();

    [GeneratedRegex(@"^# (tests|suites|pass|fail|cancelled|skipped|todo) \d+$", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 2_000)]
    private static partial Regex SummaryLine();
}
