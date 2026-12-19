using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;

namespace Ag1.Host.GitHub.Git;

/// <summary>
/// git's smart HTTP with github.com (gitprotocol-http), spoken by the Host itself through its one egress (GitHub stage 2): no git program
/// runs outside a container, none reads a repository's configuration, and the token is added by the egress at the send as HTTP basic
/// authentication, exactly as every API request gets it. Only <c>https://github.com/owner/name.git</c> is reached, only for
/// <c>git-upload-pack</c> and <c>git-receive-pack</c>; a refused sign-in is renewed once and sent again (a refused request had no effect).
/// </summary>
internal sealed class GitHubWire(IEgressClient egress, GitHubTokens tokens, GitHubConnectionStore store, GitHubKnown known)
{
    /// <summary>The origin every exchange reaches.</summary>
    public const string Origin = "https://github.com";

    /// <summary>Fetching.</summary>
    public const string UploadPack = "git-upload-pack";

    /// <summary>Pushing.</summary>
    public const string ReceivePack = "git-receive-pack";

    private static readonly EgressScope Scope = new([Origin], Local: false);

    /// <summary>The address of <paramref name="repository"/>'s <paramref name="path"/> on github.com.</summary>
    public static Uri Address(string repository, string path)
    {
        string[] parts = repository.Split('/');
        if (parts.Length != 2 || !Domain.GitHub.GitHubAccessPolicy.IsName(parts[0]) || !Domain.GitHub.GitHubAccessPolicy.IsName(parts[1]))
        {
            throw new ArgumentException("A repository is owner/name in the letters GitHub allows.", nameof(repository));
        }

        return new Uri(Origin + "/" + Uri.EscapeDataString(parts[0]) + "/" + Uri.EscapeDataString(parts[1]) + ".git/" + path);
    }

    /// <summary>A fetch or push must use one account for discovery, authorization and transfer.</summary>
    public int Account => tokens.Account;

    public void RequireAccount(int account) => tokens.RequireAccount(account);

    /// <summary>Asks for <paramref name="service"/>'s advertisement of <paramref name="repository"/>; the caller disposes the answer.</summary>
    /// <exception cref="Ag1Exception">GitHub refused, in plain words, or the egress failed.</exception>
    public Task<EgressResponse> AdvertiseAsync(int account, string repository, string service, CancellationToken cancellationToken) =>
        SendAsync(account, repository, "GET", "info/refs?service=" + service, service, body: null, cancellationToken);

    /// <summary>Sends <paramref name="body"/> to <paramref name="service"/> of <paramref name="repository"/>; the caller disposes the answer.</summary>
    /// <exception cref="Ag1Exception">GitHub refused, in plain words, or the egress failed.</exception>
    public Task<EgressResponse> ExchangeAsync(int account, string repository, string service, ReadOnlyMemory<byte> body, CancellationToken cancellationToken) =>
        SendAsync(account, repository, "POST", service, service, body, cancellationToken);

    private async Task<EgressResponse> SendAsync(int account, string repository, string method, string path, string service, ReadOnlyMemory<byte>? body, CancellationToken cancellationToken)
    {
        if (service is not (UploadPack or ReceivePack))
        {
            throw new ArgumentException("git's services are git-upload-pack and git-receive-pack.", nameof(service));
        }

        tokens.RequireAccount(account);
        await tokens.ReadyAsync(cancellationToken).ConfigureAwait(false);
        for (int attempt = 0; ; attempt++)
        {
            int seen = tokens.Generation;
            SecretHeader authorization = await tokens.AuthorizationAsync(account, git: true, cancellationToken).ConfigureAwait(false);
            EgressResponse response = await OnceAsync(repository, method, path, service, body, authorization, cancellationToken).ConfigureAwait(false);
            bool transferred = false;
            try
            {
                tokens.RequireAccount(account);
                if (response.Status == 401 && attempt == 0 && await tokens.RenewAsync(seen, cancellationToken).ConfigureAwait(false))
                {
                    continue;
                }

                if (response.Status is >= 200 and < 300)
                {
                    transferred = true;
                    return response;
                }

                string said = await ReadRefusalAsync(response.Body, cancellationToken).ConfigureAwait(false);
                tokens.RequireAccount(account);
                throw new Ag1Exception(Refusal(response.Status), Explain(repository, response, said));
            }
            finally
            {
                if (!transferred)
                {
                    await response.DisposeAsync().ConfigureAwait(false);
                }
            }
        }
    }

    private Task<EgressResponse> OnceAsync(string repository, string method, string path, string service, ReadOnlyMemory<byte>? body, SecretHeader authorization, CancellationToken cancellationToken)
    {
        List<KeyValuePair<string, string>> headers = body is null
            ? [new("Accept", "application/x-" + service + "-advertisement")]
            : [new("Content-Type", "application/x-" + service + "-request"), new("Accept", "application/x-" + service + "-result")];
        var request = new EgressRequest(method, Address(repository, path), headers, [authorization], body, Scope);
        return egress.SendAsync(request, cancellationToken);
    }

    private static async Task<string> ReadRefusalAsync(Stream body, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(body);
        char[] buffer = new char[1024];
        int read = await reader.ReadBlockAsync(buffer, cancellationToken).ConfigureAwait(false);
        return new string([.. buffer.Take(read).Where(static c => !char.IsControl(c) || c == '\n')]).Trim();
    }

    private static ErrorCode Refusal(int status) => status is 401 or 403 or 404 ? ErrorCodes.GitHubAccessDenied : ErrorCodes.GitHubStatus;

    private string Explain(string repository, EgressResponse response, string said)
    {
        if (response.Status is 301 or 302 or 307 or 308 && response.Header("Location") is { } moved)
        {
            return $"GitHub says {repository} has moved ({moved.Split('?')[0]}); nothing was sent. Use its new name.";
        }

        string? message = said.Length is > 0 and <= 300 ? said : null;
        if (GitHubFailures.Explain(response.Status, response.Header, message, store.Connection?.Way, repository, known.Installations, store.AppSlug) is { } plain)
        {
            return plain;
        }

        return response.Status switch
        {
            403 => $"GitHub does not let this account push to {repository}{(message is null ? "." : ": " + message)}",
            404 => $"GitHub found no repository {repository} that this account can reach; nothing was sent.",
            _ => $"GitHub answered {response.Status}{(message is null ? "." : ": " + message)}",
        };
    }
}
