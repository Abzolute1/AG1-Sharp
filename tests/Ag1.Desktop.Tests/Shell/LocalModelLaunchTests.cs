using Ag1.Desktop.Presentation.Shell;
using Ag1.Testing;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Desktop.Tests.Shell;

/// <summary>
/// The path "open a chat, type, get an answer from the model on this PC" with no server running (2026-12-03), with a fake launcher and
/// a fake server: nothing for a model that is not local; otherwise a calm "Starting Qwen 3.6 35B-A3B…" while it loads, the message let
/// through once the server answers, and a start that fails says exactly why with the server's own last lines and its log, and tries
/// again at the next message.
/// </summary>
public sealed class LocalModelLaunchTests : IDisposable
{
    private const string Qwen = "Qwen 3.6 35B-A3B";

    private readonly string _desktop = Directory.CreateTempSubdirectory("ag1s-local-launch-").FullName;
    private readonly List<string> _starts = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_desktop, recursive: true);

    [Fact]
    public async Task A_model_that_does_not_run_on_this_PC_is_let_through_and_nothing_is_started()
    {
        LocalModelLaunch launch = Launch(static () => null);

        bool ready = await launch.EnsureAsync(Choice(local: false), _desktop, static _ => Task.FromResult(false), Ct);

        Assert.True(ready);
        Assert.Empty(_starts);
        Assert.Null(launch.Status);
    }

    [Fact]
    public async Task The_model_on_this_PC_is_started_from_its_settings_said_calmly_and_the_message_goes_once_it_answers()
    {
        LocalModelLaunch launch = Launch(static () => null);
        var said = new List<(string? Status, string? Detail)>();
        launch.PropertyChanged += (_, _) => said.Add((launch.Status, launch.Detail));
        int asked = 0;

        bool ready = await launch.EnsureAsync(Choice(local: true), _desktop, _ => Task.FromResult(++asked > 3), Ct);

        Assert.True(ready);
        Assert.Equal(["--model q.gguf --port 8080"], _starts);
        Assert.Contains(("Starting " + Qwen + "…", LocalModelLaunch.LoadingDetail), said);
        Assert.Equal((null, null, null), (launch.Status, launch.Detail, launch.Problem));
    }

    [Fact]
    public async Task A_model_whose_server_answers_already_is_only_attached_to()
    {
        LocalModelLaunch launch = Launch(static () => null);

        bool ready = await launch.EnsureAsync(Choice(local: true), _desktop, static _ => Task.FromResult(true), Ct);

        Assert.True(ready);
        Assert.Empty(_starts);
    }

    [Fact]
    public async Task A_start_that_fails_says_why_in_plain_words_with_the_servers_last_lines_and_its_log_and_the_next_message_tries_again()
    {
        await File.WriteAllTextAsync(Path.Combine(_desktop, LocalModelStarter.LogName), "error: invalid argument: --no-mmap", Ct);
        int ended = 0;
        LocalModelLaunch launch = Launch(() => ++ended == 2 ? "exit code 1. Its last lines: error: invalid argument: --no-mmap" : null);

        bool first = await launch.EnsureAsync(Choice(local: true), _desktop, static _ => Task.FromResult(false), Ct);

        Assert.False(first);
        Assert.Equal(Qwen + " did not start. The server stopped while loading, exit code 1. Its last lines: error: invalid argument: --no-mmap Your message is kept: send it again to try once more.", launch.Problem);
        Assert.Equal(Path.Combine(_desktop, LocalModelStarter.LogName), launch.LogPath);
        Assert.Null(launch.Status);

        int asked = 0;
        bool second = await launch.EnsureAsync(Choice(local: true), _desktop, _ => Task.FromResult(++asked > 2), Ct);

        Assert.True(second);
        Assert.Equal(2, _starts.Count);
        Assert.Equal((null, null), (launch.Problem, launch.LogPath));
    }

    [Fact]
    public async Task Cancelling_the_wait_withdraws_the_send_and_the_next_attempt_can_still_use_the_server()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        LocalModelLaunch launch = Launch(static () => null, new LocalLaunchPlan(Server(), "--model q.gguf", Qwen));
        int asked = 0;
        async Task<bool> Answers(CancellationToken token)
        {
            if (++asked <= 2)
            {
                return false;
            }

            entered.TrySetResult();
            var pending = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            return await pending.Task.WaitAsync(token);
        }

        Task<bool> first = launch.EnsureAsync(Choice(local: true), _desktop, Answers, Ct);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        launch.CancelWait();
        Assert.False(await first.WaitAsync(TimeSpan.FromSeconds(10), Ct));
        Assert.False(launch.IsStarting);
        Assert.Contains("No message was sent", launch.Problem, StringComparison.Ordinal);
        Assert.True(await launch.EnsureAsync(Choice(local: true), _desktop, static _ => Task.FromResult(true), Ct));
        Assert.Null(launch.Problem);
        Assert.Single(_starts);
    }

    [Fact]
    public async Task Two_messages_sent_while_it_loads_share_one_start()
    {
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        LocalModelLaunch launch = Launch(static () => null, new LocalLaunchPlan(Server(), "--model q.gguf --port 8080", Qwen));
        int asked = 0;
        Task<bool> Answers(CancellationToken _) => ++asked <= 2 ? Task.FromResult(false) : answer.Task;

        Task<bool> first = launch.EnsureAsync(Choice(local: true), _desktop, Answers, Ct);
        Task<bool> second = launch.EnsureAsync(Choice(local: true), _desktop, Answers, Ct);
        answer.SetResult(true);

        bool[] both = await Task.WhenAll(first, second);
        Assert.Equal([true, true], both);
        Assert.Single(_starts);
    }

    private static ModelChoice Choice(bool local) => new("local", local ? Qwen : "Opus 5.5", local ? "On this PC" : "Anthropic", InUse: true, TakesEffort: !local) { Local = local, ManagedLocal = local };

    /// <summary>A clock that moves two seconds each time it is read, so that each wait of the starter passes at once.</summary>
    private static FakeTimeProvider Clock()
    {
        FakeTimeProvider time = TestClock.Create();
        time.AutoAdvanceAmount = TimeSpan.FromSeconds(2);
        return time;
    }

    private string Server()
    {
        string server = Path.Combine(_desktop, "backend", "llama-server.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(server)!);
        File.WriteAllText(server, string.Empty);
        return server;
    }

    private LocalModelLaunch Launch(Func<string?> stopped, LocalLaunchPlan? plan = null)
    {
        LocalLaunchPlan planned = plan ?? new LocalLaunchPlan(Server(), "--model q.gguf --port 8080", Qwen);
        var starter = new LocalModelStarter(
            (_, arguments, _) =>
            {
                _starts.Add(arguments);
                return null;
            },
            stopped)
        {
            Planned = _ => Task.FromResult<LocalLaunchPlan?>(planned),
        };
        return new LocalModelLaunch(starter, Clock());
    }
}
