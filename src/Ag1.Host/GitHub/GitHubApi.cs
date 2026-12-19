using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.GitHub;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Host.GitHub.Git;

namespace Ag1.Host.GitHub;

/// <summary>
/// One session's GitHub (P7.4 contract 8; plan revision 114, design notes C13; the GitHub brief of 2026-12-03): the
/// one decision point every GitHub action of the session asks (<see cref="Decide"/>), and the sending of the session's requests through
/// the Host's <see cref="GitHubClient"/>, which holds the token. Before anything is sent the request must be on the Host's list of
/// endpoints for its class, and the owner's table is asked again, so that a change applies to the next request of every session. A write
/// is sent at most once for an operation, a read at most once for each path. Every request is added to the record of what models did.
/// </summary>
internal sealed class GitHubApi : IGitHub
{
    /// <summary>The API's origin, the only one a request reaches.</summary>
    public const string Origin = GitHubClient.Origin;

    /// <summary>The vault's name for the token.</summary>
    public const string SecretRef = "github";

    /// <summary>The API version every request names (contract 8; supported until 2028-03-10).</summary>
    public const string ApiVersion = GitHubClient.ApiVersion;

    private readonly GitHubClient _client;
    private readonly Func<GitHubAccessPolicy> _policy;
    private readonly Func<GitHubModel?> _model;
    private readonly GitHubKnown _known;
    private readonly GitHubActivity? _activity;
    private readonly string? _session;
    private readonly TimeProvider _time;
    private readonly HashSet<(OperationId, string)> _sent = [];
    private readonly Lock _lock = new();
    private GitHubFolder _folder;

    /// <summary>A session's GitHub.</summary>
    /// <param name="client">The Host's sender.</param>
    /// <param name="policy">The owner's table as it is at each request.</param>
    /// <param name="model">The session's model as it is at each request.</param>
    /// <param name="folder">The repositories the chat's folder belongs to.</param>
    /// <param name="known">What the Host knows of repositories' visibility.</param>
    /// <param name="activity">The record of what models did; null for none.</param>
    /// <param name="session">The session's id, for the record.</param>
    /// <param name="time">The clock.</param>
    public GitHubApi(GitHubClient client, Func<GitHubAccessPolicy> policy, Func<GitHubModel?> model, GitHubFolder folder, GitHubKnown known, GitHubActivity? activity, string? session, TimeProvider time)
    {
        _client = client;
        _policy = policy;
        _model = model;
        _folder = folder;
        _known = known;
        _activity = activity;
        _session = session;
        _time = time;
    }

    /// <summary>Pushes and fetches (stage 2); null where the session has none (a test of the API alone).</summary>
    public GitHubGit? Git { get; init; }

    /// <summary>The write container's scratch folder, where a fetch's pack is written for git in the container; null while it has none.</summary>
    public Func<string?> Inbox { get; init; } = static () => null;

    /// <inheritdoc/>
    public GitHubVerdict Decide(GitHubQuestion question)
    {
        ArgumentNullException.ThrowIfNull(question);
        return GitHubDecision.Decide(_policy(), _model(), Folder(), question, _known.Private(question.Repository));
    }

    /// <inheritdoc/>
    GitHubFolder IGitHub.Folder => Folder();

    /// <inheritdoc/>
    public void Link(string repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        lock (_lock)
        {
            if (_folder.Own is null)
            {
                _folder = _folder with { Own = repository };
            }
        }
    }

    /// <inheritdoc/>
    public async Task<string?> DefaultBranchAsync(string repository, CancellationToken cancellationToken)
    {
        RefuseUnreadable(repository);
        return Git is null ? null : await Git.DefaultBranchAsync(repository, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<GitHubPushed> PushAsync(OperationId operationId, GitHubPushOrder order, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        GitHubGit git = Git ?? throw new Ag1Exception(ErrorCodes.GitHubUnavailable, "This session cannot push; nothing was sent.");
        GitHubModel? model = _model();
        string what = $"push {order.Branch}";
        try
        {
            Once(operationId, "push");

            // The table, asked again with the push's facts as GitHub states them: the branch, whether it is the default, whether forced.
            GitHubPushed pushed = await git.PushAsync(order, push => GitHubDecision.Table(_policy(), model, Folder(), new GitHubQuestion(order.Repository, GitHubActionClass.Push, SessionMode.Standard, Tainted: false, push), _known.Private(order.Repository)), cancellationToken).ConfigureAwait(false);
            Record(order.Repository, pushed.Commits > 0 ? $"push {pushed.Commits} commits to {order.Branch}" : what, write: true, model, pushed.Done ? "Done" : pushed.Sentence, pushed.Done ? 200 : null, pushed.Link);
            return pushed;
        }
        catch (Ag1Exception refused) when (refused.Code != ErrorCodes.GitHubRepeated)
        {
            Record(order.Repository, what, write: true, model, refused.Message, status: null, link: null);
            throw;
        }
    }

    /// <inheritdoc/>
    public async Task<GitHubFetched> FetchAsync(OperationId operationId, GitHubFetchOrder order, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        GitHubGit git = Git ?? throw new Ag1Exception(ErrorCodes.GitHubUnavailable, "This session cannot fetch; nothing was sent.");
        GitHubModel? model = _model();
        string what = order.Branch is null ? "fetch every branch" : $"fetch {order.Branch}";
        try
        {
            RefuseUnreadable(order.Repository);
            Once(operationId, "fetch");
            // The write container's scratch folder, made here when the container has not run yet; its launch grants the container its rights on it.
            string inbox = Inbox() ?? throw new Ag1Exception(ErrorCodes.GitHubUnavailable, "This session has no sandbox for changes, so nothing was fetched.");
            Directory.CreateDirectory(inbox);
            GitHubFetched fetched = await git.FetchAsync(order, inbox, cancellationToken).ConfigureAwait(false);
            Record(order.Repository, what, write: false, model, "Done", 200, "https://github.com/" + order.Repository);
            return fetched;
        }
        catch (Ag1Exception refused) when (refused.Code != ErrorCodes.GitHubRepeated)
        {
            Record(order.Repository, what, write: false, model, refused.Message, status: null, link: null);
            throw;
        }
    }

    /// <inheritdoc/>
    public async Task<GitHubChecksWait> WaitChecksAsync(OperationId operationId, string repository, string commit, TimeSpan most, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(commit);
        GitHubModel? model = _model();
        string what = "wait for the checks of " + (commit.Length > 12 ? commit[..12] : commit);
        try
        {
            RefuseUnreadable(repository);
            Once(operationId, "wait");
            GitHubChecksWait waited = await GitHubWaiting.WaitAsync(_client, repository, commit, most, _time, cancellationToken).ConfigureAwait(false);
            Record(repository, what, write: false, model, waited.Settled ? "Done" : "Still running when the wait ended", waited.Checks.Status, link: null);
            return waited;
        }
        catch (Ag1Exception refused) when (refused.Code != ErrorCodes.GitHubRepeated)
        {
            Record(repository, what, write: false, model, refused.Message, status: null, link: null);
            throw;
        }
    }

    /// <summary>Refuses, before anything is sent, a read the owner's table does not allow now.</summary>
    private void RefuseUnreadable(string repository)
    {
        GitHubVerdict table = GitHubDecision.Table(_policy(), _model(), Folder(), new GitHubQuestion(repository, GitHubActionClass.Read, SessionMode.Standard, Tainted: false), _known.Private(repository));
        if (table.Outcome == GitHubOutcome.Refuse)
        {
            throw new Ag1Exception(ErrorCodes.GitHubAccessDenied, table.Sentence);
        }
    }

    private void Once(OperationId operationId, string what)
    {
        lock (_lock)
        {
            if (!_sent.Add((operationId, what)))
            {
                throw new Ag1Exception(ErrorCodes.GitHubRepeated, $"Operation {operationId} already did this; nothing was sent again.");
            }
        }
    }

    /// <inheritdoc/>
    public async Task<GitHubResponse> SendAsync(OperationId operationId, GitHubRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        int identity = _client.Account;
        bool write = request.Writes;
        if (request.Method is not ("GET" or "POST" or "PATCH" or "PUT") || write != (request.Body is { Length: > 0 }) || (!write && request.Body.HasValue)
            || write == (request.Class == GitHubActionClass.Read)
            || !(request.PathAndQuery.StartsWith("/repos/", StringComparison.Ordinal) || IsSearch(request) || IsReady(request))
            || request.Accept is not (GitHubRequest.Json or GitHubRequest.Diff or GitHubRequest.Raw))
        {
            throw new ArgumentException("A GitHub request is a read without a body or a write with one, to a path under /repos/ or a search of one repository, asking for one of the API's media types.", nameof(request));
        }

        string[] segments = request.PathAndQuery.Split('?', 2)[0].Split('/');
        string repository = IsSearch(request) || IsReady(request) ? request.Repository! : segments.Length >= 4 ? Uri.UnescapeDataString(segments[2]) + "/" + Uri.UnescapeDataString(segments[3]) : string.Empty;
        string what = request.What ?? (write ? GitHubWords.Verb(request.Class) : "read") + " " + request.PathAndQuery.Split('?', 2)[0];
        GitHubModel? model = _model();
        try
        {
            GitHubEndpoints.Check(request.Method, request.PathAndQuery, request.Class);

            // The owner's table, asked again here, before anything is sent: it may have changed since the call was proposed.
            GitHubVerdict table = GitHubDecision.Table(_policy(), model, Folder(), new GitHubQuestion(repository, request.Class, SessionMode.Standard, Tainted: false), _known.Private(repository));
            if (table.Outcome == GitHubOutcome.Refuse)
            {
                throw new Ag1Exception(ErrorCodes.GitHubAccessDenied, table.Sentence);
            }

            lock (_lock)
            {
                if (!_sent.Add((operationId, write ? string.Empty : request.Accept + " " + request.PathAndQuery)))
                {
                    throw new Ag1Exception(ErrorCodes.GitHubRepeated, $"Operation {operationId} already sent this GitHub request; nothing was sent again.");
                }
            }

            GitHubAnswer answer = await _client.SendAsync(request.Method, request.PathAndQuery, request.Accept, request.Body, request.Class, repository, cancellationToken, identity).ConfigureAwait(false);
            Learn(identity, repository, segments, answer);
            Record(repository, what, write, model, answer.Succeeded ? "Done" : answer.Problem ?? Said(answer), answer.Status, answer.Succeeded ? LinkOf(answer.Body) : null);
            return new GitHubResponse(answer.Status, answer.Header("Content-Type"), answer.Body, answer.Truncated, answer.Succeeded ? null : answer.Problem);
        }
        catch (Ag1Exception refused) when (refused.Code != ErrorCodes.GitHubRepeated)
        {
            Record(repository, what, write, model, refused.Message, status: null, link: null);
            throw;
        }
    }

    /// <summary>Whether <paramref name="request"/> is a search of issues and pull requests held to the one repository it names (stage 2).</summary>
    internal static bool IsSearch(GitHubRequest request) =>
        request.Repository is { } repository && string.Equals(request.Method, "GET", StringComparison.Ordinal)
        && request.PathAndQuery.StartsWith("/search/issues?q=" + Uri.EscapeDataString("repo:" + repository + " "), StringComparison.Ordinal);

    /// <summary>
    /// Whether <paramref name="request"/> is the one GraphQL request (stage 2): marking a pull request of the repository it names ready for
    /// review, its body exactly <see cref="GitHubRequest.ReadyMutation"/> with a node id as its one variable.
    /// </summary>
    internal static bool IsReady(GitHubRequest request)
    {
        if (request.Repository is null || !string.Equals(request.Method, "POST", StringComparison.Ordinal) || !string.Equals(request.PathAndQuery, "/graphql", StringComparison.Ordinal) || request.Body is not { } body)
        {
            return false;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(body);
            JsonElement root = document.RootElement;
            return root.ValueKind == JsonValueKind.Object && root.EnumerateObject().Count() == 2
                && root.TryGetProperty("query", out JsonElement query) && string.Equals(query.GetString(), GitHubRequest.ReadyMutation, StringComparison.Ordinal)
                && root.TryGetProperty("variables", out JsonElement variables) && variables.ValueKind == JsonValueKind.Object && variables.EnumerateObject().Count() == 1
                && variables.TryGetProperty("id", out JsonElement id) && id.GetString() is { Length: > 0 and <= 100 } node && node.All(static c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '=');
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private GitHubFolder Folder()
    {
        GitHubFolder folder;
        lock (_lock)
        {
            folder = _folder;
        }

        return folder.Own is { } own ? folder with { OwnPrivate = _known.Private(own) } : folder;
    }

    /// <summary>Whether a repository read is private, from GitHub's own answer about it.</summary>
    private void Learn(int identity, string repository, string[] segments, GitHubAnswer answer)
    {
        if (segments.Length != 4 || !answer.Succeeded || answer.Truncated)
        {
            return;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(answer.Body);
            if (document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("private", out JsonElement value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                _known.Saw(identity, repository, value.GetBoolean());
            }

            if (document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("default_branch", out JsonElement branch) && branch.GetString() is { Length: > 0 } name)
            {
                _known.SawDefault(identity, repository, name);
            }
        }
        catch (JsonException)
        {
            // Not the repository's JSON: nothing learnt.
        }
    }

    private void Record(string repository, string what, bool write, GitHubModel? model, string result, int? status, string? link) =>
        _activity?.Add(new GitHubActivityEntryBody(GitHubActivity.Iso(_time.GetUtcNow()), repository, Capital(what), result, write, model?.Name, _session, status, link));

    /// <summary>The page on GitHub an answer names (<c>html_url</c>), only when it is on github.com.</summary>
    internal static string? LinkOf(byte[] body)
    {
        if (body.Length == 0 || body[0] != (byte)'{')
        {
            return null;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(body);
            return document.RootElement.TryGetProperty("html_url", out JsonElement page) && page.ValueKind == JsonValueKind.String
                && page.GetString() is { } address && address.StartsWith("https://github.com/", StringComparison.Ordinal) ? address : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Said(GitHubAnswer answer) =>
        answer.Message is { Length: > 0 } message ? $"GitHub answered {answer.Status}: {message}" : $"GitHub answered {answer.Status}.";

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
}
