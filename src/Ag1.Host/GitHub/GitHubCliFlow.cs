using System.Text;
using System.Text.RegularExpressions;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Host.Mcp.Catalog;

namespace Ag1.Host.GitHub;

/// <summary>
/// The GitHub CLI's browser sign-in, started by the Host for the owner as the owner's own program (2026-12-03): when <c>gh</c> is signed
/// in already, its token is taken at once; otherwise <c>gh auth login --web</c> shows a one-time code and opens GitHub's page in the
/// owner's browser, and once the owner approved it there, <c>gh auth token</c> gives the token. The CLI keeps its own credential; AG1
/// Sharp takes a copy into its vault, so that every request is sent by the Host's egress as before and nothing starts <c>gh</c> again.
/// </summary>
internal sealed partial class GitHubCliFlow : GitHubFlow
{
    /// <summary>The longest the sign-in waits for the owner: GitHub's codes last fifteen minutes.</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromMinutes(15);

    /// <summary>The longest the CLI may take to show its code, or to give its token.</summary>
    public static readonly TimeSpan Quick = TimeSpan.FromSeconds(30);

    private readonly IUserPrograms _programs;
    private readonly WorkspaceId _workspace;
    private readonly string _gh;
    private readonly IUserProgram? _login;
    private readonly StringBuilder _said;
    private char[]? _ready;

    private GitHubCliFlow(IUserPrograms programs, WorkspaceId workspace, string gh, IUserProgram? login, StringBuilder said, char[]? ready)
    {
        _programs = programs;
        _workspace = workspace;
        _gh = gh;
        _login = login;
        _said = said;
        _ready = ready;
    }

    /// <inheritdoc/>
    public override string Way => Contracts.Ipc.GitHubWays.Cli;

    /// <summary>The folder the CLI is run for, where its token is read again later.</summary>
    public WorkspaceId Workspace => _workspace;

    /// <summary>What the CLI is told: never to ask on the terminal, never to look for its updates, and the host it signs in to.</summary>
    public static IReadOnlyDictionary<string, string> Variables { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["GH_PROMPT_DISABLED"] = "1",
        ["GH_NO_UPDATE_NOTIFIER"] = "1",
        ["GH_HOST"] = "github.com",
    };

    /// <summary>Starts the sign-in with <paramref name="gh"/>: at once when the CLI is signed in, otherwise once it showed its code.</summary>
    /// <exception cref="Ag1Exception">The CLI could not be started, or ended without a code.</exception>
    public static async Task<GitHubCliFlow> StartAsync(string id, IUserPrograms programs, WorkspaceId workspace, string gh, TimeProvider time, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(programs);
        if (await TokenAsync(programs, workspace, gh, cancellationToken).ConfigureAwait(false) is { } signedIn)
        {
            return new GitHubCliFlow(programs, workspace, gh, login: null, new StringBuilder(), signedIn) { Id = id };
        }

        IUserProgram login = await programs.StartAsync(workspace, gh, ["auth", "login", "--hostname", "github.com", "--git-protocol", "https", "--web", "--skip-ssh-key"], Variables, Limit, cancellationToken).ConfigureAwait(false);
        var said = new StringBuilder();
        var code = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            // Pressing Enter where the CLI waits for it; it then opens GitHub's page in the owner's browser itself.
            await login.Input.WriteAsync("\n"u8.ToArray(), cancellationToken).ConfigureAwait(false);
            await login.Input.FlushAsync(cancellationToken).ConfigureAwait(false);
            _ = WatchAsync(login.Errors, said, code);
            _ = WatchAsync(login.Output, said, code);
            Task shown = await Task.WhenAny(code.Task, login.Exited).WaitAsync(Quick, time, cancellationToken).ConfigureAwait(false);
            if (shown != code.Task)
            {
                throw new Ag1Exception(ErrorCodes.GitHubConnectFailed, "The GitHub CLI ended without showing a code: " + Tail(said));
            }

            return new GitHubCliFlow(programs, workspace, gh, login, said, null) { Id = id, Code = await code.Task.ConfigureAwait(false), ExpiresAt = time.GetUtcNow() + Limit, IntervalSeconds = 2 };
        }
        catch (Exception failed) when (failed is Ag1Exception or TimeoutException or IOException)
        {
            await login.DisposeAsync().ConfigureAwait(false);
            throw failed is Ag1Exception ? failed : new Ag1Exception(ErrorCodes.GitHubConnectFailed, "The GitHub CLI did not show a code in time. Try again.", failed);
        }
    }

    /// <inheritdoc/>
    public override async Task<GitHubFlowStep> PollAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _ready, null) is { } ready)
        {
            return new GitHubFlowStep("connected", "Connected with the GitHub CLI's sign-in.", ready);
        }

        if (_login is null || !_login.Exited.IsCompleted)
        {
            return GitHubFlowStep.Waiting($"Enter the code {Code} on the GitHub page that opened in your browser and approve the GitHub CLI. This updates by itself once you have.");
        }

        int exit = await _login.Exited.ConfigureAwait(false);
        if (exit < 0)
        {
            return new GitHubFlowStep("expired", "The code was not approved within fifteen minutes. Start again for a new one.");
        }

        if (exit != 0)
        {
            return GitHubFlowStep.Failed("The GitHub CLI's sign-in did not finish: " + Tail(_said));
        }

        return await TokenAsync(_programs, _workspace, _gh, cancellationToken).ConfigureAwait(false) is { } token
            ? new GitHubFlowStep("connected", "Connected with the GitHub CLI's sign-in.", token)
            : GitHubFlowStep.Failed("The GitHub CLI signed in but gave no token. Run 'gh auth status' in a terminal to see why.");
    }

    /// <inheritdoc/>
    public override async ValueTask EndAsync()
    {
        if (_login is not null)
        {
            await _login.DisposeAsync().ConfigureAwait(false);
        }

        if (Interlocked.Exchange(ref _ready, null) is { } ready)
        {
            Array.Clear(ready);
        }

        await base.EndAsync().ConfigureAwait(false);
    }

    /// <summary>The CLI's token for github.com, or null when it is not signed in there; read at connecting, and again when GitHub refuses the copy kept.</summary>
    public static async Task<char[]?> TokenAsync(IUserPrograms programs, WorkspaceId workspace, string gh, CancellationToken cancellationToken)
    {
        (int exit, string output, _) = await UserPrograms.RunAsync(programs, workspace, gh, ["auth", "token", "--hostname", "github.com"], Variables, Quick, cancellationToken).ConfigureAwait(false);
        string token = output.Trim();
        return exit == 0 && token.Length is >= 8 and <= 1024 && token.All(static c => c is > ' ' and <= '~') ? token.ToCharArray() : null;
    }

    /// <summary>Reads what the CLI writes, keeping its last words, until its code is seen.</summary>
    private static async Task WatchAsync(Stream stream, StringBuilder said, TaskCompletionSource<string> code)
    {
        try
        {
            using var reader = new StreamReader(stream, Encoding.UTF8);
            while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                lock (said)
                {
                    said.AppendLine(line);
                    if (said.Length > 8_192)
                    {
                        said.Remove(0, said.Length - 8_192);
                    }
                }

                if (OneTimeCode().Match(line) is { Success: true } found)
                {
                    code.TrySetResult(found.Groups["code"].Value);
                }
            }
        }
        catch (Exception ended) when (ended is IOException or ObjectDisposedException)
        {
            // The CLI ended or was stopped; what it said is kept.
        }
    }

    private static string Tail(StringBuilder said)
    {
        lock (said)
        {
            return CatalogText.Clean(string.Join(' ', said.ToString().Split('\n').TakeLast(4)), 400) ?? "it said nothing.";
        }
    }

    [GeneratedRegex(@"\b(?<code>[A-Z0-9]{4}-[A-Z0-9]{4})\b", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex OneTimeCode();

    /// <summary>Only renew a CLI credential for the same GitHub user. Changing the active CLI account requires sign-in.</summary>
    public static async Task<char[]?> ReplacementAsync(GitHubConnection connection, IUserPrograms programs, string? gh, Providers.StagingVault vault, GitHubAccount account, CancellationToken cancellationToken)
    {
        if (gh is null || !WorkspaceId.TryParse(connection.CliWorkspace, out WorkspaceId workspace))
        {
            return null;
        }

        char[]? token = await TokenAsync(programs, workspace, gh, cancellationToken).ConfigureAwait(false);
        if (token is null)
        {
            return null;
        }

        bool same = false;
        try
        {
            if (string.Equals(GitHubTokens.Digest(token), connection.TokenDigest, StringComparison.Ordinal))
            {
                return null;
            }

            using var value = new Domain.Secrets.SecretValue(token);
            using Providers.StagingVault.Staged candidate = vault.Stage(value);
            GitHubWho who = await account.WhoAsync(cancellationToken, candidate.Reference).ConfigureAwait(false);
            same = who.Accepted && !string.IsNullOrWhiteSpace(who.Login) && (connection.UserId is { } id
                ? who.Id == id
                : string.Equals(connection.Login, who.Login, StringComparison.OrdinalIgnoreCase));
            return same ? token : null;
        }
        finally
        {
            if (!same)
            {
                Array.Clear(token);
            }
        }
    }
}
