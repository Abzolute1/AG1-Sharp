namespace Ag1.LiveSmoke;

/// <summary>What a run was set to do, as its transcript's first line records it.</summary>
/// <param name="StartedUtc">When it started.</param>
/// <param name="Model">The model.</param>
/// <param name="Effort">The effort.</param>
/// <param name="Budget">The budget in weighted tokens.</param>
/// <param name="MaxRequests">The request limit.</param>
/// <param name="MaxTokens">Each request's <c>max_tokens</c>.</param>
/// <param name="CeilingUsd">The most the run can cost.</param>
/// <param name="PriceSource">Where the prices come from.</param>
/// <param name="Offline">Whether this run talked to the loopback fixture server instead of the API.</param>
/// <param name="Extended">Whether it was the extended run (scenarios g to m).</param>
internal sealed record RunFacts(DateTimeOffset StartedUtc, string Model, string Effort, long Budget, int MaxRequests, int MaxTokens, decimal CeilingUsd, string PriceSource, bool Offline, bool Extended = false);
