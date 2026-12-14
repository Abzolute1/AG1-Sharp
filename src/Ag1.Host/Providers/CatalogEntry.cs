using Ag1.Domain.Providers;

namespace Ag1.Host.Providers;

/// <summary>One profile the catalog holds.</summary>
/// <param name="Profile">The profile.</param>
/// <param name="BuiltIn">Whether it is as this build ships it.</param>
/// <param name="Discovered">
/// Whether the Host made it for a model a connected provider lists or a server on this PC serves (provider setup of 2026-12-03).
/// </param>
internal sealed record CatalogEntry(ProviderProfile Profile, bool BuiltIn, bool Discovered = false);
