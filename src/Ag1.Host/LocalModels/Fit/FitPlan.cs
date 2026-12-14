namespace Ag1.Host.LocalModels.Fit;

/// <summary>The estimate for one model on this PC: a verdict in plain words, the numbers behind it, and the settings suggested.</summary>
/// <param name="Verdict">One of <see cref="Contracts.Ipc.FitVerdicts"/>.</param>
/// <param name="Words">The verdict as a sentence a newcomer understands, with the numbers that matter.</param>
/// <param name="Choice">The settings suggested; null when it cannot be estimated.</param>
/// <param name="Need">What the suggested settings need; null when it cannot be estimated.</param>
/// <param name="Budget">What this PC can give.</param>
internal sealed record FitPlan(string Verdict, string Words, FitChoice? Choice, FitNeed? Need, FitBudget Budget);
