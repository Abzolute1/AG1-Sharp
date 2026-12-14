using System.Text;
using Ag1.Domain.Errors;
using Ag1.Domain.GitHub;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Secrets;
using Ag1.Host.Egress;
using Ag1.Host.GitHub;
using Ag1.Host.Tests.Egress.Support;
using Ag1.Host.Tests.Mcp.Catalog.Support;
using Ag1.Host.Tests.Providers.Support;
using Ag1.Testing.Providers;
using Ag1.Testing.Secrets;

namespace Ag1.Host.Tests.GitHub;

/// <summary>
/// The Host's GitHub (P7.4 contract 8; plan revision 114, design notes C13): each request reaches
/// <c>https://api.github.com</c> alone through the Host's one egress, here to the loopback fixture behind a scripted resolver, with the
/// API's headers and the vault's token read at the send; one operation sends once; offline nothing is reached.
/// </summary>
public sealed class GitHubApiTests : IAsyncDisposable
{
    private const string Token = "ghp-canary-0123456789abcdef";
    private const string Public = "140.82.112.6";
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    private readonly FixtureServer _server = new();
    private readonly FixtureConnector _connector;
    private readonly ScriptedResolver _resolver = new();
    private readonly InMemoryVault _vault = new(Redactor.Shared);
    private readonly TestFolder _folder = new();

    public GitHubApiTests()
    {
        _connector = new FixtureConnector(_server);
        for (int answer = 0; answer < 16; answer++)
        {
            _resolver.Answer("api.github.com", Public);
        }

        _vault.Set(GitHubApi.SecretRef, Token);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync()
    {
        await _server.DisposeAsync();
        _folder.Dispose();
    }

    [Theory]
    [InlineData("GET", "/repos/octo/hello", GitHubRequest.Json)]
    [InlineData("GET", "/repos/octo/hello/issues?state=all&per_page=100&page=2", GitHubRequest.Json)]
    [InlineData("GET", "/repos/octo/hello/pulls/7", GitHubRequest.Diff)]
    [InlineData("GET", "/repos/octo/hello/contents/src/a%20b.cs?ref=v1.2", GitHubRequest.Raw)]
    public async Task A_read_reaches_the_api_with_its_headers_and_the_vaults_token_and_nothing_else(string method, string path, string accept)
    {
        _server.Answer(FixtureAnswer.Text(200, "{\"full_name\":\"octo/hello\"}", new KeyValuePair<string, string>("Content-Type", "application/json; charset=utf-8")));

        GitHubResponse response = await Api().SendAsync(new OperationId(1), new GitHubRequest(method, path, accept), Ct).WaitAsync(Bound, Ct);

        Assert.Equal((200, "application/json; charset=utf-8", false), (response.Status, response.ContentType, response.Truncated));
        Assert.Equal("{\"full_name\":\"octo/hello\"}", Encoding.UTF8.GetString(response.Body.Span));
        FixtureRequest sent = Assert.Single(_server.Requests);
        Assert.Equal((method, path), (sent.Method, sent.Target));
        Assert.Equal(
            (accept, "2022-11-28", "ag1s", "Bearer " + Token, (string?)null),
            (sent.Header("Accept"), sent.Header("X-GitHub-Api-Version"), sent.Header("User-Agent"), sent.Header("Authorization"), sent.Header("Content-Type")));
        Assert.Equal(Public, Assert.Single(_connector.Addresses).ToString());
        Assert.Equal(1, _vault.Asked);
    }

    [Fact]
    public async Task A_write_posts_its_json_body_as_given()
    {
        _server.Answer(FixtureAnswer.Text(201, "{\"html_url\":\"https://github.com/octo/hello/issues/7#issuecomment-1\"}"));
        byte[] body = Encoding.UTF8.GetBytes("{\"body\":\"Thanks!\"}");

        GitHubResponse response = await Api().SendAsync(new OperationId(2), new GitHubRequest("POST", "/repos/octo/hello/issues/7/comments", GitHubRequest.Json, body, GitHubActionClass.Comment), Ct).WaitAsync(Bound, Ct);

        Assert.True(response.Succeeded);
        FixtureRequest sent = Assert.Single(_server.Requests);
        Assert.Equal(("POST", "/repos/octo/hello/issues/7/comments", "application/json"), (sent.Method, sent.Target, sent.Header("Content-Type")));
        Assert.Equal(body, sent.Body.ToArray());
    }

    [Fact]
    public async Task A_status_that_is_not_a_success_is_answered_with_its_body_and_not_raised()
    {
        _server.Answer(FixtureAnswer.Text(404, "{\"message\":\"Not Found\"}"));

        GitHubResponse response = await Api().SendAsync(new OperationId(3), new GitHubRequest("GET", "/repos/octo/absent", GitHubRequest.Json), Ct).WaitAsync(Bound, Ct);

        Assert.Equal((404, false), (response.Status, response.Succeeded));
        Assert.Equal("{\"message\":\"Not Found\"}", Encoding.UTF8.GetString(response.Body.Span));
    }

    [Fact]
    public async Task A_second_request_of_one_operation_is_refused_before_anything_is_sent()
    {
        _server.Answer(FixtureAnswer.Text(201, "{}"));
        GitHubApi api = Api();
        var request = new GitHubRequest("POST", "/repos/octo/hello/issues/7/comments", GitHubRequest.Json, Encoding.UTF8.GetBytes("{\"body\":\"once\"}"), GitHubActionClass.Comment);
        _ = await api.SendAsync(new OperationId(4), request, Ct).WaitAsync(Bound, Ct);

        Ag1Exception repeated = await Assert.ThrowsAsync<Ag1Exception>(() => api.SendAsync(new OperationId(4), request, Ct));

        Assert.Equal(ErrorCodes.GitHubRepeated, repeated.Code);
        Assert.Single(_server.Requests);
        Assert.Equal(1, _connector.Connections);
    }

    [Fact]
    public async Task A_body_longer_than_the_limit_is_cut_and_said_to_be()
    {
        _server.Answer(FixtureAnswer.Text(200, new string('a', GitHubResponse.MaxBytes + 10)));

        GitHubResponse response = await Api().SendAsync(new OperationId(5), new GitHubRequest("GET", "/repos/octo/hello/pulls/7", GitHubRequest.Diff), Ct).WaitAsync(Bound, Ct);

        Assert.Equal((GitHubResponse.MaxBytes, true), (response.Body.Length, response.Truncated));
    }

    [Fact]
    public async Task Without_the_token_in_the_vault_nothing_is_sent()
    {
        var empty = new InMemoryVault(Redactor.Shared);

        Ag1Exception refused = await Assert.ThrowsAsync<Ag1Exception>(() => Api(empty).SendAsync(new OperationId(6), new GitHubRequest("GET", "/repos/octo/hello", GitHubRequest.Json), Ct));

        Assert.Equal(ErrorCodes.SecretUnavailable, refused.Code);
        Assert.Equal(0, _connector.Connections);
    }

    [Fact]
    public async Task Offline_the_api_is_not_reached_and_no_name_is_resolved()
    {
        var egress = new ProviderEgress(_resolver, _connector, _vault, Redactor.Shared, TimeProvider.System, offline: true, []);

        Ag1Exception refused = await Assert.ThrowsAsync<Ag1Exception>(() => Api(egress: egress).SendAsync(new OperationId(7), new GitHubRequest("GET", "/repos/octo/hello", GitHubRequest.Json), Ct));

        Assert.Equal(ErrorCodes.OfflineViolation, refused.Code);
        Assert.Equal((0, 0), (_connector.Connections, _resolver.Asked.Count));
    }

    [Theory]
    [InlineData("DELETE", "/repos/octo/hello", false)]
    [InlineData("GET", "/user", false)]
    [InlineData("GET", "/repos/octo/hello", true)]
    [InlineData("POST", "/repos/octo/hello/pulls", false)]
    [InlineData("POST", "/repos/octo/hello/pulls", true)]
    public async Task A_request_outside_the_tools_shapes_is_refused_before_anything_is_sent(string method, string path, bool withBody)
    {
        // A write must name its class; one that does not is no request the tool makes.
        var request = new GitHubRequest(method, path, GitHubRequest.Json, withBody ? Encoding.UTF8.GetBytes("{}") : (ReadOnlyMemory<byte>?)null);

        await Assert.ThrowsAsync<ArgumentException>(() => Api().SendAsync(new OperationId(8), request, Ct));

        Assert.Equal(0, _connector.Connections);
    }

    [Fact]
    public async Task A_session_has_github_only_while_the_vault_holds_the_token_and_the_host_is_online()
    {
        var egress = new ProviderEgress(_resolver, _connector, _vault, Redactor.Shared, TimeProvider.System, offline: false, []);

        IGitHub? with = await Parts(egress, _vault).SessionAsync(offline: false, static () => null, root: null, "ses_1", Ct);
        IGitHub? without = await Parts(egress, new InMemoryVault(Redactor.Shared)).SessionAsync(offline: false, static () => null, root: null, "ses_1", Ct);
        IGitHub? offline = await Parts(egress, _vault).SessionAsync(offline: true, static () => null, root: null, "ses_1", Ct);

        Assert.IsType<GitHubApi>(with);
        Assert.Null(without);
        Assert.Null(offline);
        Assert.Equal(0, _connector.Connections);
    }

    private GitHubApi Api(InMemoryVault? vault = null, IEgressClient? egress = null)
    {
        GitHubParts parts = Parts(egress ?? new ProviderEgress(_resolver, _connector, vault ?? _vault, Redactor.Shared, TimeProvider.System, offline: false, []), vault ?? _vault);
        return new GitHubApi(parts.Client, static () => GitHubAccessPolicy.Initial, static () => null, GitHubFolder.None, parts.Known, parts.Activity, "ses_1", TimeProvider.System);
    }

    private GitHubParts Parts(IEgressClient egress, InMemoryVault vault) =>
        new(_folder.Path, egress, new MemorySecrets(), vault, new FakePrograms(), static _ => null, TimeProvider.System, clientId: null);
}
