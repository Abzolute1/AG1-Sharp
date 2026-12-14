using Ag1.Domain.Ports;
using Ag1.Domain.Providers;
using Ag1.Host.Egress;

namespace Ag1.Host;

/// <summary>
/// What a Host's provider is composed with in a test (plan revision 68, design notes C2):
/// the profile in place of <c>AG1S_PROVIDER</c>'s, the seams of the provider egress, the vault, and the loopback
/// fixtures it may reach offline. The installed Host is composed with none: the built-in profile named, the system's
/// resolver, <see cref="ProviderConnector"/>, the install's vault and no fixtures.
/// </summary>
/// <param name="Profile">The profile every session talks to; null to let the Host choose as the installed one does (provider setup of 2026-12-03).</param>
/// <param name="Resolver">Names to addresses.</param>
/// <param name="Connector">A checked address to a stream.</param>
/// <param name="Vault">The keys; null for the install's own vault (C35).</param>
/// <param name="Fixtures">The loopback origins that may be reached offline.</param>
/// <param name="ModelEgress">
/// What the sessions' model requests pass through on their way to the provider egress, given that egress; null for the egress
/// itself. Only the live smoke gate (design spec §10.5) gives one: its guard, budget and recorder.
/// </param>
/// <param name="Detect">
/// The model servers the Host looks for on this PC, as a kind of the catalog and a loopback origin; none when null. The installed Host
/// looks at every kind's default ports.
/// </param>
/// <param name="Local">What local models are composed with: this PC and a stand-in release server; null for the installed Host's.</param>
/// <param name="Connect">What the MCP catalog and GitHub are composed with: stand-ins for the registry, GitHub and the owner's programs; null for the installed Host's.</param>
internal sealed record ProviderComposition(ProviderProfile? Profile, IEgressResolver Resolver, IProviderConnector Connector, ISecretVault? Vault, IReadOnlyList<string> Fixtures, Func<IEgressClient, IEgressClient>? ModelEgress = null, IReadOnlyList<KeyValuePair<string, string>>? Detect = null, LocalModels.LocalComposition? Local = null, ConnectComposition? Connect = null);
