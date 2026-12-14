using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;

namespace Ag1.Host.Egress;

/// <summary>A request that passed its shape: what it asks, where it goes, and its body.</summary>
internal sealed record EgressShaped(EgressFetchBody Fetch, EgressDestination Destination, KeyValuePair<string, string>[] Headers, byte[] Body, Ag1Exception? Failure);
