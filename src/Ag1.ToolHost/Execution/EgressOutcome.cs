using Ag1.Contracts.Ipc;

namespace Ag1.ToolHost.Execution;

/// <summary>What the Host answered: a response with its body, or a refusal with its code.</summary>
/// <param name="Result">The response, when the request was made.</param>
/// <param name="Body">The response body, the chunks joined; checked against the digest the response named.</param>
/// <param name="Refusal">The error, when it was refused or failed.</param>
internal sealed record EgressOutcome(EgressFetchResultBody? Result, byte[] Body, ErrorBody? Refusal);
