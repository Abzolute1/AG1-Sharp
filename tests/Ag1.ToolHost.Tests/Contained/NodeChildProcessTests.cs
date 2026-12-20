using System.Diagnostics;
using Ag1.Domain.Containment;
using Ag1.Domain.Tools;
using Ag1.Security.Windows.Tests.Support;
using Ag1.ToolHost.Tests.Support;
using Ag1.ToolHost.Tools;
using Ag1.Tools.Data;

namespace Ag1.ToolHost.Tests.Contained;

/// <summary>
/// 2026-12-10, a 92-minute unattended run: Node's child processes with pipes hang in the sandbox. libuv before 1.53.0 names a
/// child's pipe <c>\\?\pipe\uv\â€¦</c>, which Windows refuses in an AppContainer with ERROR_ACCESS_DENIED, and its
/// <c>uv__pipe_server</c> retries that forever as a name collision. Here with real Node builds in a real write-tier container: the
/// hang itself (a node.exe spinning at full CPU until the limit, named in the timeout), and what <see cref="NodeSandbox"/> makes of
/// it: spawnSync, execSync and execFileSync answer as they would outside, a fork fails at once with a receipt that names the pipe
/// (the other asynchronous forms run through files: <see cref="NodeAsyncChildTests"/>), and a Node whose libuv is fixed, or a
/// command with the user's full rights, is left alone.
/// </summary>
public sealed class NodeChildProcessTests
{
    /// <summary>A spawnSync round trip of every kind, printed as JSON lines so that two runs can be compared exactly.</summary>
    private const string RoundTrip = """
        const cp = require('child_process');
        const show = (name, r) => console.log(name, JSON.stringify({ status: r.status, signal: r.signal, stdout: r.stdout, stderr: r.stderr, output: r.output, error: r.error && r.error.code }));
        show('io', cp.spawnSync(process.execPath, ['-e', 'process.stdout.write("out");process.stderr.write("err");let d="";process.stdin.on("data",c=>d+=c).on("end",()=>{process.stdout.write("|"+d);process.exit(7)})'], { input: 'hello', encoding: 'utf8' }));
        show('buffers', cp.spawnSync(process.execPath, ['-e', 'process.stdout.write("b")']));
        show('timeout', cp.spawnSync(process.execPath, ['-e', 'setTimeout(()=>{},20000)'], { timeout: 1000 }));
        show('inherit', cp.spawnSync(process.execPath, ['-e', 'process.stdout.write("")'], { stdio: ['pipe', 'inherit', 'pipe'], encoding: 'utf8' }));
        show('missing', cp.spawnSync('ag1s-no-such-program', [], { encoding: 'utf8' }));
        console.log('execSync', JSON.stringify(String(cp.execSync('echo hi'))));
        try { cp.execSync(`node -e "process.stderr.write('bad');process.exit(3)"`, { stdio: 'pipe' }); } catch (e) { console.log('execSync failed', e.status, JSON.stringify(e.message), JSON.stringify(String(e.stderr))); }
        console.log('execFileSync', JSON.stringify(cp.execFileSync(process.execPath, ['-p', '40+2'], { encoding: 'utf8' })));
        try { cp.execFileSync(process.execPath, ['-e', 'process.exit(5)']); } catch (e) { console.log('execFileSync failed', e.status, JSON.stringify(e.message)); }
        """;

    private const string Esm = """
        import { spawnSync, execSync } from 'node:child_process';
        console.log('esm', spawnSync(process.execPath, ['-p', '6*7'], { encoding: 'utf8' }).stdout.trim(), String(execSync('echo esm')).trim());
        """;

    private const string Spawn = """
        const started = Date.now();
        try {
          require('child_process').spawn(process.execPath, ['-e', 'console.log("child")']).stdout.on('data', d => console.log('spawned', String(d).trim()));
        } catch (e) {
          console.log('spawn refused after', Date.now() - started, 'ms:', e.code);
          throw e;
        }
        """;

    /// <summary>A fork, which needs an IPC channel: refused at once by a Node that cannot give a child a pipe here.</summary>
    internal const string Fork = """
        if (process.argv[2] === 'child') {
          console.log('forked child');
          process.exit(0);
        }
        const started = Date.now();
        try {
          require('child_process').fork(__filename, ['child']).on('exit', code => console.log('forked', code));
        } catch (e) {
          console.log('fork refused after', Date.now() - started, 'ms:', e.code);
          throw e;
        }
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Without_the_preload_a_piped_spawnSync_spins_until_the_limit_and_the_timeout_names_the_node_still_running()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        await using NodeBench bench = await NodeBench.CreateAsync(fixture, NodeBench.Ordinary, ContainmentTier.Write);
        // node writes its own id before the call that hangs; the test learns of it from the file system, and keeps a handle to
        // the process from then on, whose times stay readable after the job has ended it.
        var started = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        string marker = Path.Combine(bench.Root, "started.pid");
        using var watcher = new FileSystemWatcher(bench.Root, "started.pid") { NotifyFilter = NotifyFilters.FileName };
        watcher.Renamed += (_, _) => started.TrySetResult(int.Parse(File.ReadAllText(marker), System.Globalization.CultureInfo.InvariantCulture));
        watcher.EnableRaisingEvents = true;

        // The tool host's NODE_OPTIONS is taken away: the hang as the run met it. The id is written whole and then renamed in place.
        long t0 = TimeProvider.System.GetTimestamp();
        // On a thread of its own: the bench's call does its work on the thread that makes it.
        Task<ToolRun> running = Task.Run(
            () => bench.ShellAsync(
                "set \"NODE_OPTIONS=--preserve-symlinks --preserve-symlinks-main\" & node -e \"const fs=require('fs');fs.writeFileSync('started.tmp',String(process.pid));fs.renameSync('started.tmp','started.pid');"
                + "require('child_process').spawnSync(process.execPath,['-e','1'],{encoding:'utf8',timeout:2000})\"",
                8_000),
            Ct);
        Assert.True(await Task.WhenAny(started.Task, running) == started.Task, "The run ended before node had started.");
        TimeSpan atEvent = TimeProvider.System.GetElapsedTime(t0);
        using Process node = Process.GetProcessById(await started.Task);
        _ = node.Handle;

        // The calibration (2026-12-11): a thread of this process spins over the same seconds, and gets the share of a core the machine
        // gives a spinner now. Quiet, node spins some 6 s; on a saturated machine it had 1.17 s, which a fixed 2 s called waiting.
        using Process self = Process.GetCurrentProcess();
        TimeSpan selfBefore = self.TotalProcessorTime;
        Task spinner = Task.Factory.StartNew(
            () =>
            {
                while (!running.IsCompleted)
                {
                    Thread.SpinWait(1_000);
                }
            },
            Ct,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);
        ToolRun run = await running;
        TimeSpan ended = TimeProvider.System.GetElapsedTime(t0);
        await spinner;
        self.Refresh();
        TimeSpan spun = self.TotalProcessorTime - selfBefore;
        await node.WaitForExitAsync(Ct);
        TimeSpan cpu = node.TotalProcessorTime;
        TestContext.Current.SendDiagnosticMessage("node started at {0}, the run ended at {1}, node used {2} of CPU, the calibration spinner {3}", atEvent, ended, cpu, spun);
        Assert.Equal(ToolStatus.TimedOut, run.Status);
        Assert.Contains("The command ran longer than 8000 ms and was stopped; still running then: cmd.exe, node.exe.", run.Receipt.Error!.Message, StringComparison.Ordinal);

        // Its own 2-second timeout never fired: the parent spun before any child existed, on the CPU all the while. A node that waits
        // uses a tenth of a second or two to start; one that spins gets a spinner's share, of which a third is asked, and never less
        // than half a second.
        Assert.True(cpu > TimeSpan.FromSeconds(0.5) && cpu > spun / 3, $"The hanging node.exe used {cpu} of CPU in its eight seconds, a spinner beside it {spun}; it was waiting, not spinning.");
        Assert.Null(run.Data<ShellData>().Blocked);
    }

    [Fact]
    public async Task Both_child_process_paths_work_under_a_long_sandbox_profile()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        await using NodeBench bench = await NodeBench.CreateAsync(fixture, NodeBench.Ordinary, ContainmentTier.Write);
        await bench.WriteAsync("long-temp.js", """
            const cp = require('node:child_process');
            const fs = require('node:fs');
            const os = require('node:os');
            const path = require('node:path');
            const dir = path.join(os.tmpdir(), 'x'.repeat(150), 'y'.repeat(115));
            fs.mkdirSync(dir, { recursive: true });
            process.env.TEMP = process.env.TMP = dir;
            if (os.tmpdir().length <= 260) throw Error('Expected a long path');
            const args = ['-e', 'process.stdout.write("ok")'];
            const sync = cp.execFileSync(process.execPath, args, { encoding: 'utf8' });
            cp.execFile(process.execPath, args, (err, stdout) => {
              if (err) throw err;
              console.log(sync, stdout);
            });
            """);

        ToolRun run = await bench.ShellAsync("node long-temp.js", 60_000);
        string output = run.Data<ShellData>().Tail;
        Assert.True(run.ExitCode == 0, output);
        Assert.Equal("ok ok", output.Trim());
    }

    [Fact]
    public async Task In_the_sandbox_spawnSync_execSync_and_execFileSync_answer_exactly_as_they_do_outside_it()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        await using NodeBench bench = await NodeBench.CreateAsync(fixture, NodeBench.Ordinary, ContainmentTier.Write);
        await bench.WriteAsync("round-trip.js", RoundTrip);
        await bench.WriteAsync("esm.mjs", Esm);

        ToolRun contained = await bench.ShellAsync("node round-trip.js", 60_000);
        ToolRun esm = await bench.ShellAsync("node esm.mjs", 60_000);
        string outside = await bench.OutsideAsync("round-trip.js");

        string inside = contained.Data<ShellData>().Tail;
        Assert.True(contained.ExitCode == 0, inside);
        Assert.Equal(Lines(outside), Lines(inside));
        Has("""io {"status":7,"signal":null,"stdout":"out|hello","stderr":"err","output":[null,"out|hello","err"]}""", inside);
        Has("""timeout {"status":null,"signal":"SIGTERM",""", inside);
        Has("\"error\":\"ETIMEDOUT\"", inside);
        Has("""execSync "hi\r\n""", inside);
        Has("execSync failed 3 \"Command failed: node -e \\\"process.stderr.write('bad');process.exit(3)\\\"\\nbad\" \"bad\"", inside);
        Has("""execFileSync "42\n""", inside);
        Has("execFileSync failed 5", inside);
        Assert.Equal(Lines(outside), Lines(inside));
        Assert.True(esm.ExitCode == 0, esm.Data<ShellData>().Tail);
        Assert.Contains("esm 42 esm", esm.Data<ShellData>().Tail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_fork_fails_at_once_and_the_receipt_names_the_pipe_while_a_piped_spawn_and_node_test_run()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        await using NodeBench bench = await NodeBench.CreateAsync(fixture, NodeBench.Ordinary, ContainmentTier.Write);
        await bench.WriteAsync("spawn.js", Spawn);
        await bench.WriteAsync("fork.js", Fork);
        await bench.WriteAsync(Path.Combine("test", "one.test.js"), "require('node:test')('one', () => {});\n");

        long started = TimeProvider.System.GetTimestamp();
        ToolRun fork = await bench.ShellAsync("node fork.js", 60_000);
        TimeSpan refusedIn = TimeProvider.System.GetElapsedTime(started);
        ToolRun spawn = await bench.ShellAsync("node spawn.js", 60_000);
        ToolRun test = await bench.ShellAsync("node --test test/one.test.js", 60_000);
        ToolRun isolated = await bench.ShellAsync("node --experimental-test-isolation=none --test test/one.test.js", 60_000);

        ShellData data = fork.Data<ShellData>();
        Assert.NotEqual(0, fork.ExitCode);
        Assert.Contains("[" + NodeSandbox.Marker + "] This Node (libuv 1.51.0) cannot give a child process an IPC channel", data.Tail, StringComparison.Ordinal);
        Assert.Contains("fork refused after", data.Tail, StringComparison.Ordinal);
        Assert.Equal((SandboxHints.Pipe, SandboxHints.NodeNote), (data.Blocked, data.Note));
        Assert.Contains("note: " + SandboxHints.NodeNote, fork.Text, StringComparison.Ordinal);

        // The first piped call of a session waits for the probe (at most three seconds), not for a time limit.
        Assert.True(refusedIn < TimeSpan.FromSeconds(30), $"The refused fork took {refusedIn}.");
        foreach (ToolRun ran in (ToolRun[])[spawn, test, isolated])
        {
            Assert.True(ran.ExitCode == 0, ran.Data<ShellData>().Tail);
            Assert.Equal((null, null), (ran.Data<ShellData>().Blocked, ran.Data<ShellData>().Note));
        }

        Assert.Contains("spawned child", spawn.Data<ShellData>().Tail, StringComparison.Ordinal);
        Assert.Contains("# pass 1", test.Data<ShellData>().Tail, StringComparison.Ordinal);
        Assert.Contains("# pass 1", isolated.Data<ShellData>().Tail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_cmd_child_whose_exit_code_the_files_lose_is_refused_rather_than_answered_wrongly()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        await using NodeBench bench = await NodeBench.CreateAsync(fixture, NodeBench.Ordinary, ContainmentTier.Write);

        // The same cmd with no redirection keeps its exit code through the files; with 1>&2 it ends 0xC0000005 (measured
        // 2026-12-10 in this container also with one handle for both, an input file, append or r+ files, TEMP, and NUL).
        await bench.WriteAsync("control.js", "try { require('child_process').execSync('echo good & exit 3', { stdio: 'pipe' }); } catch (e) { console.log('control status', e.status, String(e.stdout).trim()); }\n");
        await bench.WriteAsync("crash.js", "require('child_process').execSync('echo bad 1>&2 & exit 3', { stdio: 'pipe' });\n");

        ToolRun control = await bench.ShellAsync("node control.js", 60_000);
        ToolRun crash = await bench.ShellAsync("node crash.js", 60_000);

        Has("control status 3 good", control.Data<ShellData>().Tail);
        ShellData data = crash.Data<ShellData>();
        Assert.True(crash.ExitCode == 1, data.Tail);
        Has("[" + NodeSandbox.Marker + "] This Node (libuv 1.51.0) cannot give a child process a pipe in the AG1 sandbox, so the child ran with files", data.Tail);
        Has("it ended with 0xC0000005", data.Tail);
        Assert.Equal((SandboxHints.Pipe, SandboxHints.NodeNote + SandboxHints.NodeLostNote), (data.Blocked, data.Note));
    }

    [Theory]
    [InlineData(NodeBench.Ordinary, "1.51.0", false)]
    [InlineData("nodejs-v26.14.0", "1.52.1", false)]
    [InlineData("node-v22.17.1-libuv-localpipe", "1.51.0", true)]
    public async Task Each_node_is_probed_once_and_only_one_that_cannot_give_a_child_a_pipe_is_changed(string build, string libuv, bool pipesWork)
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        await using NodeBench bench = await NodeBench.CreateAsync(fixture, build, ContainmentTier.Write);
        await bench.WriteAsync("fork.js", Fork);

        ToolRun version = await bench.ShellAsync("node -p process.versions.uv", 60_000);
        ToolRun first = await bench.ShellAsync("node fork.js", 60_000);
        long started = TimeProvider.System.GetTimestamp();
        ToolRun second = await bench.ShellAsync("node fork.js", 60_000);
        TimeSpan again = TimeProvider.System.GetElapsedTime(started);

        Assert.Equal(libuv, version.Data<ShellData>().Tail.Trim());
        foreach (ToolRun run in (ToolRun[])[first, second])
        {
            string tail = run.Data<ShellData>().Tail;
            Assert.True(pipesWork ? run.ExitCode == 0 && tail.Contains("forked child", StringComparison.Ordinal) : run.ExitCode != 0 && tail.Contains(NodeSandbox.Marker, StringComparison.Ordinal), tail);
        }

        // The second call reads what the first one's probe found.
        Assert.True(again < TimeSpan.FromSeconds(10), $"The second call took {again}.");
    }

    [Fact]
    public async Task With_the_users_full_rights_nothing_is_added_and_a_piped_child_works_as_node_made_it()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        await using NodeBench bench = await NodeBench.CreateAsync(fixture, NodeBench.Ordinary, ContainmentTier.HostControl);
        await bench.WriteAsync("spawn.js", Spawn);
        await bench.WriteAsync("round-trip.js", RoundTrip);

        ToolRun options = await bench.ShellAsync("echo [%NODE_OPTIONS%]", 60_000);
        ToolRun spawn = await bench.ShellAsync("node spawn.js", 60_000);
        ToolRun roundTrip = await bench.ShellAsync("node round-trip.js", 60_000);

        Assert.DoesNotContain("ag1s", options.Data<ShellData>().Tail, StringComparison.OrdinalIgnoreCase);
        Assert.True(spawn.ExitCode == 0, spawn.Data<ShellData>().Tail);
        Assert.Contains("spawned child", spawn.Data<ShellData>().Tail, StringComparison.Ordinal);
        Assert.Equal(Lines(await bench.OutsideAsync("round-trip.js")), Lines(roundTrip.Data<ShellData>().Tail));
    }

    private static void Has(string expected, string text) => Assert.True(text.Contains(expected, StringComparison.Ordinal), $"Not found: {expected}\nin:\n{text}");

    private static string[] Lines(string text) =>
        [.. text.Split('\n').Select(static line => line.TrimEnd('\r')).Where(static line => line.Length > 0)];
}
