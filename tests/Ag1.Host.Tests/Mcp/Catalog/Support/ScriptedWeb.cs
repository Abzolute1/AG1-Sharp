using System.Text;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;

namespace Ag1.Host.Tests.Mcp.Catalog.Support;

/// <summary>
/// A stand-in for the registry and GitHub in place of the network (2026-12-03): each address answered as the test scripts it, every
/// request kept with its headers, body and scope, and an address nobody scripted answered 404.
/// </summary>
internal sealed class ScriptedWeb : IEgressClient
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Func<EgressRequest, Answer>> _answers = new(StringComparer.Ordinal);
    private readonly List<EgressRequest> _requests = [];

    /// <summary>What every answer waits for: a test holds the web back with a task it completes later; none by default.</summary>
    public Task Held { get; set; } = Task.CompletedTask;

    /// <summary>Every request, in order.</summary>
    public IReadOnlyList<EgressRequest> Requests
    {
        get
        {
            lock (_gate)
            {
                return [.. _requests];
            }
        }
    }

    /// <summary>Answers <paramref name="url"/> with <paramref name="status"/>, <paramref name="body"/> and <paramref name="headers"/>.</summary>
    public void Serve(string url, int status, string body, params (string Name, string Value)[] headers) =>
        Serve(url, _ => new Answer(status, body, headers));

    /// <summary>Answers <paramref name="url"/> with <paramref name="status"/> and the bytes <paramref name="body"/>, an image say.</summary>
    public void Serve(string url, int status, byte[] body) =>
        Serve(url, _ => new Answer(status, string.Empty, [], body));

    /// <summary>Answers <paramref name="url"/> as <paramref name="answer"/> decides from the request.</summary>
    public void Serve(string url, Func<EgressRequest, Answer> answer)
    {
        lock (_gate)
        {
            _answers[url] = answer;
        }
    }

    /// <summary>The text of a request's body.</summary>
    public static string BodyOf(EgressRequest request) => request.Body is { } body ? Encoding.UTF8.GetString(body.Span) : string.Empty;

    /// <summary>A request's header, or null.</summary>
    public static string? HeaderOf(EgressRequest request, string name) =>
        request.Headers.FirstOrDefault(header => string.Equals(header.Key, name, StringComparison.OrdinalIgnoreCase)).Value;

    public async Task<EgressResponse> SendAsync(EgressRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await Held.WaitAsync(cancellationToken).ConfigureAwait(false);
        Func<EgressRequest, Answer>? answer;
        lock (_gate)
        {
            _requests.Add(request);
            answer = _answers.GetValueOrDefault(request.Uri.AbsoluteUri);
        }

        Answer given = answer?.Invoke(request) ?? new Answer(404, "{\"message\":\"Not Found\"}", []);
        IReadOnlyList<KeyValuePair<string, string>> headers = [.. given.Headers.Select(static header => new KeyValuePair<string, string>(header.Name, header.Value))];
        return new EgressResponse(given.Status, headers, new MemoryStream(given.Bytes ?? Encoding.UTF8.GetBytes(given.Body)), new MemoryStream());
    }

    /// <summary>One scripted answer.</summary>
    internal sealed record Answer(int Status, string Body, IReadOnlyList<(string Name, string Value)> Headers, byte[]? Bytes = null);
}
