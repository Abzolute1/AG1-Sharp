namespace Ag1.Host.LocalModels.Downloads;

/// <summary>What a finisher made of a download.</summary>
/// <param name="Result">What it made, for a client to act on: the model's file, or the backend's id.</param>
/// <param name="Words">What it made, for a person, in one sentence.</param>
internal sealed record DownloadOutcome(string Result, string Words);
