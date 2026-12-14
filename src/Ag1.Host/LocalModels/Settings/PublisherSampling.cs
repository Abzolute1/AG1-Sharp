using Ag1.Domain.Providers;
using Ag1.Host.LocalModels.Gguf;
using Ag1.Host.LocalModels.Library;

namespace Ag1.Host.LocalModels.Settings;

/// <summary>
/// The sampling a model's publisher recommends: what its file says (<c>general.sampling.*</c>), and, for a family whose model card
/// gives values its files do not carry, those values wherever the file is silent (value by value since D-P8-97). Qwen 4 (architecture
/// <c>qwen4*</c>): the card's thinking-mode values, temperature 1.0, top-p 0.95, top-k 20, min-p 0 (presence penalty 0 is llama.cpp's
/// own default). Any model the file and this list say nothing of
/// is left to llama.cpp's defaults, as before. The server is started with the thinking values; a request that turns reasoning off
/// carries the card's non-thinking values (<see cref="OffOf(GgufFacts?)"/>, D-P8-94).
/// </summary>
internal static class PublisherSampling
{
    /// <summary>Qwen 4's thinking-mode values from its model card: what its server is started with.</summary>
    public static readonly (double Temperature, double TopP, long TopK, double MinP) Qwen4Thinking = (1.0, 0.95, 20, 0.0);

    /// <summary>
    /// Qwen 4's non-thinking values from its model card, which a request with reasoning off carries: temperature 0.7, top-p 0.8, top-k
    /// 20 (min-p 0 as started). The card's presence penalty of 1.5 is not sent: the harness's answers are code and tool calls, where
    /// repeated tokens are needed, and the card says a higher penalty may cost performance (the orchestrator's delegated choice).
    /// </summary>
    public static readonly WireSampling Qwen4NonThinking = new(0.7, 0.8, 20);

    /// <summary>The sampling a request with reasoning off carries for the model <paramref name="facts"/> describes; null for any other family.</summary>
    public static WireSampling? OffOf(GgufFacts? facts) => facts is not null && IsQwen4(facts) ? Qwen4NonThinking : null;

    /// <summary>
    /// <see cref="OffOf(GgufFacts?)"/> for the model in <paramref name="modelFile"/>, as a server on this PC names it: the library's model
    /// one of whose files it is, by full path; null for any other path, a path that is not full, or a library that cannot be read now.
    /// </summary>
    public static WireSampling? OffOf(ModelLibrary library, string modelFile) => OffOf(FactsOf(library, modelFile));

    /// <summary>
    /// Whether the model in <paramref name="modelFile"/>, as a server on this PC names it, is the library's Qwen 4: such a model is
    /// given answers of up to 65,536 tokens (row D-P8-105). False for any other path, as <see cref="OffOf(ModelLibrary, string)"/>.
    /// </summary>
    public static bool IsQwen4(ModelLibrary library, string modelFile) => FactsOf(library, modelFile) is { } facts && IsQwen4(facts);

    /// <summary>
    /// <see cref="OffOf(GgufFacts?)"/> for a model whose server says its family, <paramref name="family"/>, and whose file is no library
    /// model's (Strata, 2026-12-10): the card's non-thinking values for a <c>qwen4*</c> family; null for any other word.
    /// </summary>
    public static WireSampling? OffOfFamily(string family) => IsQwen4Family(family) ? Qwen4NonThinking : null;

    /// <summary>Whether <paramref name="family"/>, a family's word as a server or a header says it, is Qwen 4's (<c>qwen4*</c>, ordinal).</summary>
    public static bool IsQwen4Family(string family)
    {
        ArgumentNullException.ThrowIfNull(family);
        return family.StartsWith("qwen4", StringComparison.Ordinal);
    }

    /// <summary>The facts of the library's model one of whose files is <paramref name="modelFile"/>; null when none is or the library cannot be read.</summary>
    private static GgufFacts? FactsOf(ModelLibrary library, string modelFile)
    {
        ArgumentNullException.ThrowIfNull(library);
        ArgumentNullException.ThrowIfNull(modelFile);
        try
        {
            if (!Path.IsPathFullyQualified(modelFile))
            {
                return null;
            }

            string full = Path.GetFullPath(modelFile);
            LibraryModel? model = library.List().FirstOrDefault(one => one.Parts.Any(part => string.Equals(Path.GetFullPath(part), full, StringComparison.OrdinalIgnoreCase)));
            return model?.Facts;
        }
        catch (Exception failed) when (failed is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or Ag1.Domain.Errors.Ag1Exception)
        {
            return null;
        }
    }

    /// <summary>The recommended sampling of the model <paramref name="facts"/> describes; every value null when none is known.</summary>
    public static (double? Temperature, double? TopP, long? TopK, double? MinP) Of(GgufFacts? facts)
    {
        if (facts is null)
        {
            return default;
        }

        var said = facts.Sampling;
        if (!IsQwen4(facts))
        {
            return said;
        }

        // Qwen 4 (D-P8-97, 2026-12-04): each value the file leaves out is the card's. The owner's Qwen 4 file says temperature, top-p
        // and top-k but not min-p, which llama.cpp would otherwise leave at its own 0.05 where the card says 0.
        return (said.Temperature ?? Qwen4Thinking.Temperature, said.TopP ?? Qwen4Thinking.TopP, said.TopK ?? Qwen4Thinking.TopK, said.MinP ?? Qwen4Thinking.MinP);
    }

    /// <summary>Whether <paramref name="facts"/> describe a Qwen 4 model (architecture <c>qwen4*</c>).</summary>
    public static bool IsQwen4(GgufFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        return IsQwen4Family(facts.Architecture);
    }
}
