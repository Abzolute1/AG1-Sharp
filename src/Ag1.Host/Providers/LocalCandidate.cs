using Ag1.Host.Providers.Catalog;

namespace Ag1.Host.Providers;

/// <summary>Where the Host looks for a server: a kind at one loopback origin.</summary>
/// <param name="Server">The kind.</param>
/// <param name="Origin">The origin, <c>http://127.0.0.1:</c> and a port.</param>
/// <param name="Port">The port.</param>
internal sealed record LocalCandidate(CatalogLocalServer Server, string Origin, int Port);
