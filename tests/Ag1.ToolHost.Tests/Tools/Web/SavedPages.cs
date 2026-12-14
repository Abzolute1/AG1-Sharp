using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Primitives;
using Ag1.ToolHost.Execution;

namespace Ag1.ToolHost.Tests.Tools.Web;

/// <summary>
/// Real pages saved on 2026-12-03 as test data (<c>Pages</c>): DuckDuckGo's HTML and lite results and its human check, Bing's web and
/// news feeds, three articles of different shapes (Wikipedia, MDN, the Python documentation), Cloudflare's "Just a moment..." page and
/// an RFC as a PDF; and a stand-in for the Host's egress that answers by address and records every request.
/// </summary>
internal static class SavedPages
{
    /// <summary>The bytes of a saved page.</summary>
    public static byte[] Bytes(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Tools", "Web", "Pages", name));

    /// <summary>The text of a saved page.</summary>
    public static string Text(string name) => Encoding.UTF8.GetString(Bytes(name));

    /// <summary>An answer of the Host's egress.</summary>
    public static EgressOutcome Answer(int status, byte[] body, string? type = null, string? location = null, bool truncated = false)
    {
        var headers = new List<EgressHeaderBody>();
        if (type is not null)
        {
            headers.Add(new("Content-Type", type));
        }

        if (location is not null)
        {
            headers.Add(new("Location", location));
        }

        return new EgressOutcome(new EgressFetchResultBody(status, headers, body.Length, Sha256Digest.Compute(body), truncated), body, null);
    }

    /// <summary>The Host's egress as test data: each request is recorded and answered by <c>answer</c>.</summary>
    internal sealed class Egress(Func<EgressFetchBody, EgressOutcome> answer) : IEgressChannel
    {
        private readonly Lock _gate = new();
        private readonly List<EgressFetchBody> _requests = [];

        public IReadOnlyList<EgressFetchBody> Requests
        {
            get
            {
                lock (_gate)
                {
                    return [.. _requests];
                }
            }
        }

        /// <summary>The body of request <paramref name="index"/>, as text.</summary>
        public string Body(int index) => Requests[index].Body is { } body ? Encoding.ASCII.GetString(Convert.FromBase64String(body)) : string.Empty;

        public Task<EgressOutcome> FetchAsync(EgressFetchBody fetch, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                _requests.Add(fetch);
            }

            return Task.FromResult(answer(fetch));
        }
    }
}
