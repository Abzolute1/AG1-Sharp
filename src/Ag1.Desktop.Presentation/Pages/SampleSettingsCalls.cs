using Ag1.Contracts.Ipc;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// A scripted Host for Settings: each method answers from a responder given to it, in the contract's own bodies, and every request is
/// kept so a test can read what was sent. The tests drive the pages with it; a debug build's gallery shows every page filled with it
/// (<c>AG1S_DESKTOP_SAMPLES</c>), with no key, no model file and no download. A method with no responder is refused as an older Host
/// refuses one it does not know.
/// </summary>
public sealed class SampleSettingsCalls : ISettingsCalls
{
    private readonly Dictionary<string, Func<object, object>> _responders = new(StringComparer.Ordinal);
    private readonly List<(string Method, object Body)> _sent = [];
    private readonly Lock _gate = new();

    public SampleSettingsCalls(bool owner = true)
    {
        IsOwner = owner;
    }

    /// <inheritdoc />
    public bool IsOwner { get; }

    /// <summary>Every request sent so far, in order.</summary>
    public IReadOnlyList<(string Method, object Body)> Sent
    {
        get
        {
            lock (_gate)
            {
                return [.. _sent];
            }
        }
    }

    /// <summary>Answers <paramref name="method"/> with what <paramref name="responder"/> makes of the request's body; replaces an earlier one.</summary>
    public SampleSettingsCalls On<TRequest, TResponse>(string method, Func<TRequest, TResponse> responder)
        where TRequest : class
        where TResponse : class
    {
        ArgumentNullException.ThrowIfNull(responder);
        lock (_gate)
        {
            _responders[method] = body => responder((TRequest)body);
        }

        return this;
    }

    /// <summary>Refuses <paramref name="method"/> with <paramref name="words"/>, as the Host refuses with its own.</summary>
    public SampleSettingsCalls Refuse(string method, string words, string code = "AG1-TEST-001")
    {
        lock (_gate)
        {
            _responders[method] = _ => throw new HostCallException(code, words);
        }

        return this;
    }

    /// <inheritdoc />
    public Task<TResponse> CallAsync<TRequest, TResponse>(string method, TRequest body, CancellationToken cancellationToken)
        where TRequest : class
        where TResponse : class
    {
        ArgumentNullException.ThrowIfNull(body);
        cancellationToken.ThrowIfCancellationRequested();
        Func<object, object>? responder;
        lock (_gate)
        {
            _sent.Add((method, body));
            _ = _responders.TryGetValue(method, out responder);
        }

        if (responder is null)
        {
            throw new HostCallException(Ag1.Domain.Errors.ErrorCodes.UnknownKindOrMethod.Value, "Unknown method " + method);
        }

        try
        {
            return Task.FromResult((TResponse)responder(body));
        }
        catch (HostCallException refused)
        {
            return Task.FromException<TResponse>(refused);
        }
    }
}
