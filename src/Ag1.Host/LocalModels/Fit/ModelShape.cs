namespace Ag1.Host.LocalModels.Fit;

/// <summary>
/// What the memory estimate needs to know of a model, read from its GGUF header (or, before a download, from the curated list):
/// how its weights divide over its layers, and how large its memory of the conversation (the KV cache) grows per token.
/// </summary>
/// <param name="LayerBytes">The bytes of each repeated layer's weights (<c>blk.N.*</c>), in layer order.</param>
/// <param name="ExpertBytes">The bytes of each layer's mixture-of-experts weights (<c>*_exps</c>), part of <paramref name="LayerBytes"/>; all 0 for a dense model.</param>
/// <param name="OutputBytes">The output head that goes to the graphics card with the last layer (<c>output.weight</c>, or the tied embeddings).</param>
/// <param name="InputBytes">The weights that always stay in system memory (the token embeddings), and anything else outside the layers.</param>
/// <param name="KvValuesPerToken">Per layer, the numbers the KV cache keeps for one token: <c>head_count_kv × (key_length + value_length)</c>; 0 for a layer without attention.</param>
/// <param name="SlidingWindow">Per layer, the window of a sliding-window attention layer in tokens, or 0 for a layer that keeps the whole context.</param>
/// <param name="RecurrentBytes">The fixed state of recurrent (state-space or linear-attention) layers, for one sequence, in bytes.</param>
/// <param name="Vocabulary">The number of tokens of the vocabulary, which sizes the logits buffer.</param>
/// <param name="Embedding">The width of the model (<c>embedding_length</c>).</param>
/// <param name="Heads">The attention heads (<c>head_count</c>), which size the attention scores without flash attention.</param>
/// <param name="TrainedContext">The context length the model was trained for.</param>
internal sealed record ModelShape(
    IReadOnlyList<long> LayerBytes,
    IReadOnlyList<long> ExpertBytes,
    long OutputBytes,
    long InputBytes,
    IReadOnlyList<long> KvValuesPerToken,
    IReadOnlyList<long> SlidingWindow,
    long RecurrentBytes,
    long Vocabulary,
    long Embedding,
    long Heads,
    long TrainedContext)
{
    /// <summary>The number of repeated layers.</summary>
    public int Layers => LayerBytes.Count;

    /// <summary>Whether it is a mixture-of-experts model.</summary>
    public bool IsMixture => ExpertBytes.Any(static bytes => bytes > 0);

    /// <summary>All of its weights.</summary>
    public long WeightBytes => LayerBytes.Sum() + OutputBytes + InputBytes;
}
