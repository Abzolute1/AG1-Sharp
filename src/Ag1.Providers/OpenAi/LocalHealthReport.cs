namespace Ag1.Providers.OpenAi;

/// <summary>A local server's health, for status display.</summary>
/// <param name="State">What the answer means.</param>
/// <param name="Status">The HTTP status, when there was an answer.</param>
public sealed record LocalHealthReport(LocalHealthState State, int? Status);
