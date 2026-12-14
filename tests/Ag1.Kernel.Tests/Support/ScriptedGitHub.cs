using System.Text;
using Ag1.Domain.GitHub;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;

namespace Ag1.Kernel.Tests.Support;

/// <summary>
/// A session's GitHub as a test scripts it (plan revision 114, design notes C13): the answer to each request, with
/// every request it was asked to send kept in order; its decisions are the real decision point's over the table, model and folder the
/// test sets (2026-12-03). Pushes, fetches and waits for checks (stage 2) are answered as the test scripts them and kept too.
/// </summary>
internal sealed class ScriptedGitHub : IGitHub
{
    private readonly List<(OperationId Operation, GitHubRequest Request)> _sent = [];
    private readonly List<GitHubQuestion> _asked = [];
    private readonly List<GitHubPushOrder> _pushes = [];
    private readonly List<GitHubFetchOrder> _fetches = [];
    private readonly List<(string Repository, string Commit, TimeSpan Most)> _waits = [];

    /// <summary>What a request is answered with.</summary>
    public Func<GitHubRequest, GitHubResponse> Answer { get; set; } = static _ => Json(200, "{}");

    /// <summary>What a push comes to; a push done unless a test says otherwise.</summary>
    public Func<GitHubPushOrder, GitHubPushed> Pushed { get; set; } = static order =>
        new(true, $"Pushed {order.Branch}.", order.Repository, order.Branch, null, order.Commit, "https://github.com/" + order.Repository + "/tree/" + order.Branch, order.Commits.Count);

    /// <summary>What a fetch comes to; nothing new unless a test says otherwise.</summary>
    public Func<GitHubFetchOrder, GitHubFetched> Fetched { get; set; } = static _ => new(new Dictionary<string, string>(StringComparer.Ordinal), "main", null, 0);

    /// <summary>What a wait for checks comes to; settled with no checks unless a test says otherwise.</summary>
    public Func<string, GitHubChecksWait> Waited { get; set; } = static _ =>
        new(true, Json(200, """{"state":"success","statuses":[]}"""), Json(200, """{"total_count":0,"check_runs":[]}"""), 1, TimeSpan.Zero);

    /// <summary>The default branch of every repository asked about.</summary>
    public string? DefaultBranch { get; set; } = "main";

    /// <summary>Every request sent, in order.</summary>
    public IReadOnlyList<(OperationId Operation, GitHubRequest Request)> Sent => _sent;

    /// <summary>Every question the decision point was asked, in order.</summary>
    public IReadOnlyList<GitHubQuestion> Asked => _asked;

    /// <summary>Every push, in order.</summary>
    public IReadOnlyList<GitHubPushOrder> Pushes => _pushes;

    /// <summary>Every fetch, in order.</summary>
    public IReadOnlyList<GitHubFetchOrder> Fetches => _fetches;

    /// <summary>Every wait for checks, in order.</summary>
    public IReadOnlyList<(string Repository, string Commit, TimeSpan Most)> Waits => _waits;

    /// <summary>The repositories linked to the folder, in order.</summary>
    public List<string> Linked { get; } = [];

    /// <summary>The owner's table; the product's first one unless a test sets another.</summary>
    public GitHubAccessPolicy Policy { get; set; } = GitHubAccessPolicy.Initial;

    /// <summary>The session's model; null for not known.</summary>
    public GitHubModel? Model { get; set; }

    /// <summary>The repositories of the chat's folder; none unless a test sets them.</summary>
    public GitHubFolder Folder { get; set; } = GitHubFolder.None;

    /// <summary>Whether a repository asked about is private; null for not known.</summary>
    public Func<string, bool?> Private { get; set; } = static _ => null;

    /// <summary>An answer with a JSON body.</summary>
    public static GitHubResponse Json(int status, string body, string? problem = null) => new(status, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(body), Truncated: false, problem);

    /// <inheritdoc/>
    public GitHubVerdict Decide(GitHubQuestion question)
    {
        ArgumentNullException.ThrowIfNull(question);
        _asked.Add(question);
        return GitHubDecision.Decide(Policy, Model, Folder, question, Private(question.Repository));
    }

    /// <inheritdoc/>
    public Task<GitHubResponse> SendAsync(OperationId operationId, GitHubRequest request, CancellationToken cancellationToken)
    {
        _sent.Add((operationId, request));
        return Task.FromResult(Answer(request));
    }

    /// <inheritdoc/>
    public Task<string?> DefaultBranchAsync(string repository, CancellationToken cancellationToken) => Task.FromResult(DefaultBranch);

    /// <inheritdoc/>
    public Task<GitHubPushed> PushAsync(OperationId operationId, GitHubPushOrder order, CancellationToken cancellationToken)
    {
        _pushes.Add(order);
        return Task.FromResult(Pushed(order));
    }

    /// <inheritdoc/>
    public Task<GitHubFetched> FetchAsync(OperationId operationId, GitHubFetchOrder order, CancellationToken cancellationToken)
    {
        _fetches.Add(order);
        return Task.FromResult(Fetched(order));
    }

    /// <inheritdoc/>
    public Task<GitHubChecksWait> WaitChecksAsync(OperationId operationId, string repository, string commit, TimeSpan most, CancellationToken cancellationToken)
    {
        _waits.Add((repository, commit, most));
        return Task.FromResult(Waited(commit));
    }

    /// <inheritdoc/>
    public void Link(string repository)
    {
        Linked.Add(repository);
        if (Folder.Own is null)
        {
            Folder = Folder with { Own = repository };
        }
    }
}
