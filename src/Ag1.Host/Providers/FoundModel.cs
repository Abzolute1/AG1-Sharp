namespace Ag1.Host.Providers;

/// <summary>A model a server on this PC serves.</summary>
/// <param name="Id">The model's id requests name it by: its name, or <c>local</c> for a one-model server whose name is not fit to send.</param>
/// <param name="Name">Its name as the server gave it, cleaned, for a person.</param>
/// <param name="ContextWindow">The context size the server loaded; null when it did not say.</param>
/// <param name="Levels">The reasoning levels the server reports for it, with a word for no reasoning its template lists; null when it did not say.</param>
/// <param name="ModelFile">The file of the model as the server names it, untrusted, only compared with the library's; null when it did not say.</param>
/// <param name="OffSampling">The sampling a request with no reasoning carries, when the model is known to be of a family whose card gives it (D-P8-94).</param>
/// <param name="LongAnswers">Whether the model is a Qwen 4, whose answers may run to 65,536 tokens (D-P8-105).</param>
/// <param name="Family">
/// The model's family as a program alike to its server's kind says it (2026-12-10): a lower-case word of letters and digits, such as
/// <c>qwen4</c>, untrusted, used only when its file is no library model's; null when it did not say.
/// </param>
internal sealed record FoundModel(string Id, string Name, int? ContextWindow, IReadOnlyList<string>? Levels, string? ModelFile = null, Ag1.Domain.Providers.WireSampling? OffSampling = null, bool LongAnswers = false, string? Family = null);
