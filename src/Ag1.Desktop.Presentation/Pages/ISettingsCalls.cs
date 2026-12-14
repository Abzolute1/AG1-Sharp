namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// The seam between Settings' pages and the Host: one request and its answer, by the contract's method names and bodies
/// (<c>Ag1.Contracts.Ipc</c>). The window's connection is one (<see cref="HostSettingsCalls"/>); the tests and the gallery's scripted
/// data are another (<see cref="SampleSettingsCalls"/>), so every page is built and checked against exactly what the Host would say.
/// </summary>
public interface ISettingsCalls
{
    /// <summary>Whether this window is the owner's: only the owner changes the library, settings, backends and downloads.</summary>
    bool IsOwner { get; }

    /// <summary>Sends <paramref name="body"/> as <paramref name="method"/> and returns the answer.</summary>
    /// <exception cref="Ag1.Contracts.Ipc.HostCallException">The Host refused it, in its own words, or the connection ended.</exception>
    Task<TResponse> CallAsync<TRequest, TResponse>(string method, TRequest body, CancellationToken cancellationToken)
        where TRequest : class
        where TResponse : class;
}
