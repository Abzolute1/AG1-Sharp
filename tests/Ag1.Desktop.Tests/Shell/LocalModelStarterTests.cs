using Ag1.Desktop.Presentation.Shell;
using Ag1.Testing;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Desktop.Tests.Shell;

/// <summary>
/// The local model's start (plan revisions 139 and 140): the person's settings read as written; no start when the server answers;
/// one start, then a wait until it answers; a clear word when nothing is set up; and an end after five minutes of no answer.
/// </summary>
public sealed class LocalModelStarterTests : IDisposable
{
    private readonly string _desktop = Directory.CreateTempSubdirectory("ag1s-local-model-").FullName;
    private readonly List<(string Executable, string Arguments)> _starts = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Executable => Path.Combine(_desktop, "llama-server.exe");

    [Fact]
    public void The_settings_are_read_as_written_with_comments_and_quotes_left_out()
    {
        Settings();

        Assert.Equal((Executable, "--model \"C:\\models\\a b.gguf\" --port 8080"), LocalModelStarter.Read(_desktop));
        Assert.Equal((null, null), LocalModelStarter.Read(Path.Combine(_desktop, "absent")));
    }

    [Fact]
    public async Task A_server_that_answers_is_not_started_again()
    {
        Settings();

        string? problem = await Starter().EnsureAsync(_desktop, static _ => Task.FromResult(true), Clock(), Ct);

        Assert.Null(problem);
        Assert.Empty(_starts);
    }

    [Fact]
    public async Task A_server_that_does_not_answer_is_started_once_and_waited_for_until_it_answers()
    {
        Settings();
        LocalModelStarter starter = Starter();
        int asked = 0;

        // Loading: the first three questions find no model; the fourth finds it.
        string? problem = await starter.EnsureAsync(_desktop, _ => Task.FromResult(++asked > 3), Clock(), Ct);
        string? again = await starter.EnsureAsync(_desktop, _ => Task.FromResult(false), Clock(), Ct);

        Assert.Null(problem);
        Assert.Equal(4, asked);
        Assert.Equal([(Executable, "--model \"C:\\models\\a b.gguf\" --port 8080")], _starts);

        // A second wait never starts a second server; with no answer it ends at the limit.
        Assert.Equal("The server was started but did not answer within 5 minutes. Its log may say why.", again);
        Assert.Single(_starts);
    }

    [Fact]
    public async Task With_nothing_set_up_it_says_where_to_set_it_and_starts_nothing()
    {
        string? problem = await Starter().EnsureAsync(_desktop, static _ => Task.FromResult(false), Clock(), Ct);

        Assert.Equal("No model on this PC is set up yet. Add one in Settings, Models, Local models.", problem);
        Assert.Empty(_starts);
    }

    [Fact]
    public async Task A_server_that_could_not_be_started_says_why_and_is_tried_again_next_time()
    {
        Settings();
        int tries = 0;
        var starter = new LocalModelStarter((_, _, _) => ++tries == 1 ? "refused" : null, static () => null);

        string? first = await starter.EnsureAsync(_desktop, static _ => Task.FromResult(false), Clock(), Ct);
        int asked = 0;
        string? second = await starter.EnsureAsync(_desktop, _ => Task.FromResult(++asked > 1), Clock(), Ct);

        Assert.Equal(("refused", (string?)null, 2), (first, second, tries));
    }

    [Fact]
    public async Task A_server_that_stops_while_loading_is_said_at_once_with_why_and_started_again_next_time()
    {
        Settings();
        int asked = 0;
        LocalModelStarter starter = Starter(() => ++asked >= 2 ? "exit code 1. Its last lines: couldn't bind to port 8080" : null);

        string? problem = await starter.EnsureAsync(_desktop, static _ => Task.FromResult(false), Clock(), Ct);
        string? again = await starter.EnsureAsync(_desktop, static _ => Task.FromResult(true), Clock(), Ct);
        int answered = 0;
        string? restarted = await starter.EnsureAsync(_desktop, _ => Task.FromResult(++answered > 1), Clock(), Ct);

        Assert.Equal("The server stopped while loading, exit code 1. Its last lines: couldn't bind to port 8080", problem);
        Assert.Equal(2, asked);
        Assert.Null(again);
        Assert.Null(restarted);
        Assert.Equal(2, _starts.Count);
    }

    [Fact]
    public async Task The_server_starts_from_the_settings_of_Local_models_before_the_older_file_and_one_that_answers_is_only_attached_to()
    {
        Settings();
        string backend = Path.Combine(_desktop, "backend", "llama-server.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(backend)!);
        await File.WriteAllTextAsync(backend, string.Empty, Ct);
        Func<CancellationToken, Task<LocalLaunchPlan?>> plan = _ => Task.FromResult<LocalLaunchPlan?>(new LocalLaunchPlan(backend, "--model \"C:\\models\\q.gguf\" --host 127.0.0.1 --port 8080 --ctx-size 90000", "Qwen 3.6 35B-A3B"));

        // A server that answers is attached to: nothing is started, whatever the settings say.
        Assert.Null(await Starter(plan).EnsureAsync(_desktop, static _ => Task.FromResult(true), Clock(), Ct));
        Assert.Empty(_starts);

        // One that does not answer is started from the model's settings, not from local-server.txt.
        int asked = 0;
        Assert.Null(await Starter(plan).EnsureAsync(_desktop, _ => Task.FromResult(++asked > 1), Clock(), Ct));
        Assert.Equal([(backend, "--model \"C:\\models\\q.gguf\" --host 127.0.0.1 --port 8080 --ctx-size 90000")], _starts);

        // Settings that cannot start a server say why, and start nothing.
        plan = static _ => Task.FromResult<LocalLaunchPlan?>(new LocalLaunchPlan(null, string.Empty, "Qwen", "No llama.cpp backend is set up yet. Add one, or download one, in Settings, Models, Backends."));
        Assert.Equal("No llama.cpp backend is set up yet. Add one, or download one, in Settings, Models, Backends.", await Starter(plan).EnsureAsync(_desktop, static _ => Task.FromResult(false), Clock(), Ct));
        Assert.Single(_starts);

        // No plan (no library on this Host): the older file stands.
        plan = static _ => Task.FromResult<LocalLaunchPlan?>(null);
        int again = 0;
        Assert.Null(await Starter(plan).EnsureAsync(_desktop, _ => Task.FromResult(++again > 1), Clock(), Ct));
        Assert.Equal((Executable, "--model \"C:\\models\\a b.gguf\" --port 8080"), _starts[^1]);
    }

    [Fact]
    public async Task What_a_server_started_from_a_plan_runs_is_known_while_it_runs_and_only_then()
    {
        Settings();
        string backend = Path.Combine(_desktop, "backend", "llama-server.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(backend)!);
        await File.WriteAllTextAsync(backend, string.Empty, Ct);
        var planned = new LocalLaunchPlan(backend, "--ctx-size 90000", "Qwen 4 35B-A3B", ModelId: "qwen4");
        bool alive = true;
        LocalModelStarter Make(Func<CancellationToken, Task<LocalLaunchPlan?>> plan) => new((executable, arguments, _) =>
        {
            _starts.Add((executable, arguments));
            return null;
        }, static () => null, () => alive)
        {
            Planned = plan,
        };

        // Nothing started: nothing to say. One attached to (it answered already) was not started here either.
        LocalModelStarter starter = Make(_ => Task.FromResult<LocalLaunchPlan?>(planned));
        Assert.Null(starter.Running);
        Assert.Null(await starter.EnsureAsync(_desktop, static _ => Task.FromResult(true), Clock(), Ct));
        Assert.Null(starter.Running);

        // Started from the plan: its model while it runs, nothing once it ended.
        int asked = 0;
        Assert.Null(await starter.EnsureAsync(_desktop, _ => Task.FromResult(++asked > 1), Clock(), Ct));
        Assert.Equal(planned, starter.Running);
        alive = false;
        Assert.Null(starter.Running);

        // Started from the older file: which model it runs is not known.
        alive = true;
        LocalModelStarter older = Make(static _ => Task.FromResult<LocalLaunchPlan?>(null));
        int again = 0;
        Assert.Null(await older.EnsureAsync(_desktop, _ => Task.FromResult(++again > 1), Clock(), Ct));
        Assert.Null(older.Running);
    }

    [Fact]
    public async Task A_backends_own_command_that_exits_with_0_while_its_server_loads_is_waited_past_until_the_server_answers()
    {
        LocalModelStarter starter = Launcher(out Action<uint> exit);
        int asked = 0;

        // The launcher exits with 0 at the second look; the server answers at the fourth.
        string? problem = await starter.EnsureAsync(_desktop, _ =>
        {
            if (++asked == 2)
            {
                exit(0);
            }

            return Task.FromResult(asked > 4);
        }, Clock(), Ct);

        Assert.Null(problem);
        Assert.Equal(5, asked);
        Assert.Equal([(LauncherPath, "-NoProfile -File Start-DevStrata.ps1")], _starts);
    }

    [Fact]
    public async Task A_backends_own_command_that_fails_is_said_at_once_and_one_that_exits_with_0_but_never_serves_ends_at_the_limit()
    {
        LocalModelStarter failing = Launcher(out Action<uint> fail);
        int asked = 0;
        string? failed = await failing.EnsureAsync(_desktop, _ => Ended(++asked, fail, 1), Clock(), Ct);

        LocalModelStarter quiet = Launcher(out Action<uint> done);
        int looked = 0;
        string? never = await quiet.EnsureAsync(_desktop, _ => Ended(++looked, done, 0), Clock(), Ct);

        Assert.Equal("The server stopped while loading, exit code 1. Its last lines: the port is taken", failed);
        Assert.Equal("The server was started but did not answer within 5 minutes. Its log may say why.", never);
        Assert.Equal((2, 2), (_starts.Count, asked));
    }

    /// <summary>No answer; at the second look the launcher ends with <paramref name="code"/>.</summary>
    private static Task<bool> Ended(int look, Action<uint> exit, uint code)
    {
        if (look == 2)
        {
            exit(code);
        }

        return Task.FromResult(false);
    }

    [Fact]
    public async Task A_server_started_by_a_launcher_that_has_exited_is_started_again_when_it_no_longer_answers_not_waited_for()
    {
        LocalModelStarter starter = Launcher(out Action<uint> exit);
        int asked = 0;
        Assert.Null(await starter.EnsureAsync(_desktop, _ => Task.FromResult(++asked > 1), Clock(), Ct));

        // The launcher exits with 0 after its server answered; later the server is gone. The next attempt starts the launcher again.
        exit(0);
        int again = 0;
        Assert.Null(await starter.EnsureAsync(_desktop, _ => Task.FromResult(++again > 1), Clock(), Ct));
        Assert.Equal(2, _starts.Count);

        // And once more when the launcher's exit was seen while it loaded.
        LocalModelStarter seen = Launcher(out Action<uint> seenExit);
        int loading = 0;
        Assert.Null(await seen.EnsureAsync(_desktop, _ =>
        {
            if (++loading == 2)
            {
                seenExit(0);
            }

            return Task.FromResult(loading > 3);
        }, Clock(), Ct));
        int later = 0;
        Assert.Null(await seen.EnsureAsync(_desktop, _ => Task.FromResult(++later > 1), Clock(), Ct));
        Assert.Equal(4, _starts.Count);
    }

    [Fact]
    public async Task A_llama_server_that_still_runs_is_waited_for_not_started_again()
    {
        Settings();
        LocalModelStarter starter = Starter();
        int asked = 0;
        Assert.Null(await starter.EnsureAsync(_desktop, _ => Task.FromResult(++asked > 1), Clock(), Ct));

        string? waited = await starter.EnsureAsync(_desktop, static _ => Task.FromResult(false), Clock(), Ct);

        Assert.Equal("The server was started but did not answer within 5 minutes. Its log may say why.", waited);
        Assert.Single(_starts);
    }

    public void Dispose() => Directory.Delete(_desktop, recursive: true);

    /// <summary>A clock that moves two seconds each time it is read, so that each wait of the starter passes at once.</summary>
    private static FakeTimeProvider Clock()
    {
        FakeTimeProvider time = TestClock.Create();
        time.AutoAdvanceAmount = TimeSpan.FromSeconds(2);
        return time;
    }

    private string LauncherPath => Path.Combine(_desktop, "pwsh.exe");

    /// <summary>
    /// A starter whose plan is a backend's own command, with a process that runs until <paramref name="exit"/> ends it with a code; its
    /// end is reported once, as <c>LocalModelServer</c> does, and a new start runs it again.
    /// </summary>
    private LocalModelStarter Launcher(out Action<uint> exit)
    {
        File.WriteAllText(LauncherPath, string.Empty);
        uint? code = null;
        uint? reported = null;
        exit = ended => code = ended;
        Func<string?> stopped = () =>
        {
            if (code is not { } ended)
            {
                return null;
            }

            (reported, code) = (ended, null);
            return ended == 0 ? "exit code 0." : "exit code " + ended + ". Its last lines: the port is taken";
        };
        var plan = new LocalLaunchPlan(LauncherPath, "-NoProfile -File Start-DevStrata.ps1", "Qwen 4", ModelId: "qwen4", OwnCommand: true);
        var starter = new LocalModelStarter(
            (executable, arguments, _) =>
            {
                _starts.Add((executable, arguments));
                (code, reported) = (null, null);
                return null;
            },
            stopped,
            alive: null,
            exitCode: () => reported)
        {
            Planned = _ => Task.FromResult<LocalLaunchPlan?>(plan),
        };
        return starter;
    }

    private LocalModelStarter Starter(Func<string?>? stopped = null) => new(
        (executable, arguments, _) =>
        {
            _starts.Add((executable, arguments));
            return null;
        },
        stopped ?? (static () => null));

    private LocalModelStarter Starter(Func<CancellationToken, Task<LocalLaunchPlan?>> plan) => new(
        (executable, arguments, _) =>
        {
            _starts.Add((executable, arguments));
            return null;
        },
        static () => null)
    {
        Planned = plan,
    };

    private void Settings()
    {
        File.WriteAllText(Executable, string.Empty);
        File.WriteAllLines(Path.Combine(_desktop, LocalModelStarter.FileName), ["# the person's own", $"executable=\"{Executable}\"", "arguments=--model \"C:\\models\\a b.gguf\" --port 8080"]);
    }
}
