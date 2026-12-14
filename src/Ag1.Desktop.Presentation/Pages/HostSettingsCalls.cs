using Ag1.Desktop.Presentation.Hosting;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>Settings' requests over the window's connection to the Host; every answer is the Host's (contract 1).</summary>
public sealed class HostSettingsCalls : ISettingsCalls
{
    private readonly HostConnection _connection;

    public HostSettingsCalls(HostConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        _connection = connection;
    }

    /// <inheritdoc />
    public bool IsOwner => _connection.IsOwner;

    /// <inheritdoc />
    public Task<TResponse> CallAsync<TRequest, TResponse>(string method, TRequest body, CancellationToken cancellationToken)
        where TRequest : class
        where TResponse : class => _connection.CallAsync<TRequest, TResponse>(method, body, cancellationToken);
}
