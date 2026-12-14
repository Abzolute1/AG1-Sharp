using Ag1.Host.LocalModels.Fit;

namespace Ag1.Host.LocalModels.Sources;

/// <summary>
/// A recommended model's shape, from its original <c>config.json</c>, for the estimate before its download: the layers, the attention
/// heads and how wide each is, the vocabulary and width, the trained context, and for a mixture of experts its experts' share of a
/// layer's weights.
/// </summary>
/// <param name="Layers">Its layers.</param>
/// <param name="Heads">Its attention heads.</param>
/// <param name="KvHeads">Its key and value heads.</param>
/// <param name="HeadDim">The width of each head.</param>
/// <param name="Embedding">Its width.</param>
/// <param name="Vocabulary">Its vocabulary.</param>
/// <param name="Context">The context it was trained for.</param>
/// <param name="Experts">Its experts; 0 for a dense model.</param>
/// <param name="ExpertsUsed">The experts that answer each token.</param>
/// <param name="ExpertShare">The share of a layer's weights its experts take.</param>
/// <param name="SlidingWindow">The window of its sliding-window layers; 0 for none.</param>
/// <param name="SlidingPeriod">Every this many layers, one keeps the whole context and the others slide (2 for every other).</param>
internal sealed record HfShape(int Layers, int Heads, int KvHeads, int HeadDim, int Embedding, int Vocabulary, int Context, int Experts = 0, int ExpertsUsed = 0, double ExpertShare = 0, int SlidingWindow = 0, int SlidingPeriod = 0)
{
    /// <summary>
    /// The shape of a file of <paramref name="bytes"/> stored as <paramref name="quantisation"/>: the token embeddings and the output head
    /// take <c>vocabulary × width</c> numbers each at the quantisation's bits per weight (at most 30 % of the file between them); the
    /// layers share the rest evenly.
    /// </summary>
    public ModelShape ToShape(long bytes, string? quantisation)
    {
        double bits = quantisation?.ToUpperInvariant() switch
        {
            "Q8_0" => 8.5,
            "Q6_K" => 6.6,
            "Q5_K_M" or "Q5_K_S" => 5.7,
            "MXFP4" => 4.25,
            "F16" or "BF16" => 16,
            _ => 4.85,
        };
        long table = (long)((double)Vocabulary * Embedding * bits / 8);
        long outside = Math.Min(2 * table, (long)(bytes * 0.3));
        long layer = (bytes - outside) / Layers;
        long kv = (long)KvHeads * HeadDim * 2;
        return new ModelShape(
            [.. Enumerable.Repeat(layer, Layers)],
            [.. Enumerable.Repeat((long)(layer * ExpertShare), Layers)],
            outside / 2,
            outside - (outside / 2),
            [.. Enumerable.Repeat(kv, Layers)],
            [.. Enumerable.Range(0, Layers).Select(index => SlidingPeriod > 1 && (index + 1) % SlidingPeriod != 0 ? (long)SlidingWindow : 0)],
            0,
            Vocabulary,
            Embedding,
            Heads,
            Context);
    }
}
