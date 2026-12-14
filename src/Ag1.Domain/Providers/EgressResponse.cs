namespace Ag1.Domain.Providers;

/// <summary>
/// A response as it arrives (plan revision 61, C3): the status, the headers without cookies, and the body as a stream read
/// while it is sent. Disposing it ends the exchange and closes the connection.
/// </summary>
public sealed class EgressResponse : IAsyncDisposable
{
    private readonly IDisposable _exchange;

    /// <summary>A response whose exchange <paramref name="exchange"/> owns and ends.</summary>
    public EgressResponse(int status, IReadOnlyList<KeyValuePair<string, string>> headers, Stream body, IDisposable exchange)
    {
        Status = status;
        Headers = headers;
        Body = body;
        _exchange = exchange;
    }

    /// <summary>The HTTP status.</summary>
    public int Status { get; }

    /// <summary>The response's headers, cookies left out.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Headers { get; }

    /// <summary>The body, read as it arrives.</summary>
    public Stream Body { get; }

    /// <summary>The first value of the header <paramref name="name"/>, or null.</summary>
    public string? Header(string name) =>
        Headers.Where(header => string.Equals(header.Key, name, StringComparison.OrdinalIgnoreCase)).Select(static header => header.Value).FirstOrDefault();

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await Body.DisposeAsync().ConfigureAwait(false);
        _exchange.Dispose();
    }
}
