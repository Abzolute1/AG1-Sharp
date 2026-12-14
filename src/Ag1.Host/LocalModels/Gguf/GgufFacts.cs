using System.Globalization;
using Ag1.Host.LocalModels.Fit;

namespace Ag1.Host.LocalModels.Gguf;

/// <summary>What a model file says about itself, read from its header (and its parts' headers) without loading its weights.</summary>
/// <param name="Name">Its name (<c>general.name</c>), or its file name.</param>
/// <param name="Architecture">Its architecture (<c>general.architecture</c>), such as <c>llama</c> or <c>qwen3moe</c>.</param>
/// <param name="Parameters">How many numbers its weights hold, summed over every tensor.</param>
/// <param name="SizeLabel">Its size as its publisher labels it (<c>general.size_label</c>, such as <c>35B-A3B</c>), else from <paramref name="Parameters"/>.</param>
/// <param name="Quantisation">How its weights are stored, such as <c>Q4_K_M</c>; null when unknown.</param>
/// <param name="TrainedContext">The context length it was trained for; null when the file does not say.</param>
/// <param name="ChatTemplate">Whether it carries its own chat template.</param>
/// <param name="Experts">For a mixture-of-experts model, how many experts it has and how many answer each token; null for a dense model.</param>
/// <param name="IsProjector">Whether the file is a vision projector (an <c>mmproj</c> file) rather than a model.</param>
/// <param name="Sampling">The sampling its publisher recommends (<c>general.sampling.*</c>): temperature, top-p, top-k and min-p, each null when not given.</param>
/// <param name="Shape">Its shape for the memory estimate; null when the header does not say enough.</param>
/// <param name="ShapeReason">Why there is no shape.</param>
/// <param name="IsAddOn">
/// Whether the file is an add-on of a model rather than a model: a per-layer word table (Qwen 4's "engram", architecture
/// <c>*_ple</c>, loaded with <c>--ple</c>) or a separate draft head (<c>mtp-*.gguf</c>). Like a projector, it is never listed as a model.
/// </param>
/// <param name="HasTable">Whether the model has a per-layer word table (<c>per_layer_token_embd</c>), which can stay on disk and be read on demand.</param>
/// <param name="HasDraftHead">Whether the model carries its own draft head for speculative decoding (<c>nextn_predict_layers</c>, MTP).</param>
internal sealed record GgufFacts(
    string Name,
    string Architecture,
    long Parameters,
    string SizeLabel,
    string? Quantisation,
    long? TrainedContext,
    bool ChatTemplate,
    (long Total, long Used)? Experts,
    bool IsProjector,
    (double? Temperature, double? TopP, long? TopK, double? MinP) Sampling,
    ModelShape? Shape,
    string? ShapeReason,
    bool IsAddOn = false,
    bool HasTable = false,
    bool HasDraftHead = false)
{
    /// <summary>The name of the per-layer word table's tensor, as llama.cpp's <c>-ot</c> pattern names it.</summary>
    public const string TableTensor = "per_layer_token_embd";

    /// <summary>The facts of the model whose first part is <paramref name="fileName"/> and whose parts' headers are <paramref name="parts"/>.</summary>
    public static GgufFacts From(string fileName, IReadOnlyList<GgufHeader> parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        GgufHeader first = parts[0];
        string architecture = first.Text("general.architecture") ?? "unknown";
        long parameters = parts.SelectMany(static part => part.Tensors).Sum(static tensor => tensor.Elements);
        bool projector = string.Equals(first.Text("general.type"), "mmproj", StringComparison.Ordinal) || string.Equals(architecture, "clip", StringComparison.Ordinal)
            || fileName.Contains("mmproj", StringComparison.OrdinalIgnoreCase);
        bool addOn = !projector && IsAddOnFile(fileName, architecture, first);
        bool table = parts.SelectMany(static part => part.Tensors).Any(static tensor => tensor.Name.StartsWith(TableTensor, StringComparison.Ordinal));
        bool draftHead = first.Number(first.Key("nextn_predict_layers")) is > 0;
        long? experts = first.Number(first.Key("expert_count"));
        (ModelShape? shape, string? reason) = projector ? (null, "it is a vision projector, loaded with a model") : addOn ? (null, "it is an add-on loaded with a model") : GgufShape.From(parts);
        return new GgufFacts(
            Clean(first.Text("general.name")) ?? Path.GetFileNameWithoutExtension(fileName),
            architecture,
            parameters,
            Clean(first.Text("general.size_label")) ?? Label(parameters),
            QuantNames.Of(fileName, first.Number("general.file_type")),
            first.Number(first.Key("context_length")) is > 0 and var trained ? trained : null,
            first.Text("tokenizer.chat_template") is { Length: > 0 },
            experts is > 1 ? (experts.Value, first.Number(first.Key("expert_used_count")) ?? 0) : null,
            projector,
            (first.Fraction("general.sampling.temp"), first.Fraction("general.sampling.top_p"), first.Number("general.sampling.top_k"), first.Fraction("general.sampling.min_p")),
            shape,
            reason,
            addOn,
            table && !addOn,
            draftHead && !addOn);
    }

    /// <summary>
    /// Whether a file that is not a projector is an add-on of a model: a word table (its architecture ends in <c>_ple</c>, or every tensor
    /// is the table), or a separate draft head (named <c>mtp-*</c>, or every tensor is a draft layer's).
    /// </summary>
    private static bool IsAddOnFile(string fileName, string architecture, GgufHeader first)
    {
        if (architecture.EndsWith("_ple", StringComparison.Ordinal) || Path.GetFileName(fileName).StartsWith("mtp-", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return first.Tensors.Count > 0 && first.Number(first.Key("block_count")) is null
            && first.Tensors.All(static tensor => tensor.Name.StartsWith(TableTensor, StringComparison.Ordinal) || tensor.Name.Contains(".nextn.", StringComparison.Ordinal));
    }

    /// <summary>A parameter count as people write it: <c>7.6B</c>, <c>494M</c>.</summary>
    public static string Label(long parameters) => parameters switch
    {
        >= 1_000_000_000 => (parameters / 1e9).ToString(parameters >= 10_000_000_000 ? "0" : "0.#", CultureInfo.InvariantCulture) + "B",
        >= 1_000_000 => (parameters / 1e6).ToString("0", CultureInfo.InvariantCulture) + "M",
        _ => parameters.ToString(CultureInfo.InvariantCulture),
    };

    /// <summary>Text from the file, which is untrusted: control characters removed, at most 120 characters, null when empty.</summary>
    private static string? Clean(string? text)
    {
        if (text is null)
        {
            return null;
        }

        string kept = new([.. text.Where(static character => !char.IsControl(character)).Take(120)]);
        return kept.Trim() is { Length: > 0 } trimmed ? trimmed : null;
    }
}
