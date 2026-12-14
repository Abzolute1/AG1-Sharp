using Ag1.Host.LocalModels.Fit;

namespace Ag1.Host.LocalModels.Gguf;

/// <summary>
/// The shape of a model for the memory estimate, from the headers of its file or of every part of a split file. When the header does
/// not say what the estimate needs (its layers, or its attention heads for a model with attention), there is no shape and the reason is
/// said: the estimate then says it cannot estimate rather than guess.
/// </summary>
internal static class GgufShape
{
    /// <summary>The shape of the model whose parts' headers are <paramref name="parts"/>, or why there is none.</summary>
    public static (ModelShape? Shape, string? Reason) From(IReadOnlyList<GgufHeader> parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        GgufHeader first = parts[0];
        if (first.Number(first.Key("block_count")) is not { } count || count is <= 0 or > 4_096)
        {
            return (null, "the file does not say how many layers the model has");
        }

        int layers = (int)count;
        long[] layerBytes = new long[layers];
        long[] expertBytes = new long[layers];
        long output = 0;
        long embeddings = 0;
        long other = 0;
        foreach (GgufTensor tensor in parts.SelectMany(static part => part.Tensors))
        {
            if (tensor.Layer is { } layer && layer < layers)
            {
                layerBytes[layer] += tensor.Bytes;
                expertBytes[layer] += tensor.IsExperts ? tensor.Bytes : 0;
            }
            else if (tensor.Name.StartsWith("output", StringComparison.Ordinal))
            {
                output += tensor.Bytes;
            }
            else if (string.Equals(tensor.Name, "token_embd.weight", StringComparison.Ordinal))
            {
                embeddings += tensor.Bytes;
            }
            else
            {
                other += tensor.Bytes;
            }
        }

        // Tied embeddings: llama.cpp puts a copy of the token embeddings on the output layer's device.
        bool tied = !parts.SelectMany(static part => part.Tensors).Any(static tensor => string.Equals(tensor.Name, "output.weight", StringComparison.Ordinal));
        (long[]? kv, string? reason) = KvValues(first, layers);
        if (kv is null)
        {
            return (null, reason);
        }

        long vocabulary = first.ArrayLengths.TryGetValue("tokenizer.ggml.tokens", out long tokens) ? tokens : first.Number(first.Key("vocab_size")) ?? 0;
        var shape = new ModelShape(
            layerBytes,
            expertBytes,
            output + (tied ? embeddings : 0),
            embeddings + other,
            kv,
            Windows(first, layers),
            Recurrent(first, kv),
            vocabulary,
            first.Number(first.Key("embedding_length")) ?? 0,
            first.Number(first.Key("attention.head_count")) ?? 0,
            first.Number(first.Key("context_length")) ?? 0);
        return shape.TrainedContext <= 0 ? (null, "the file does not say the context length the model was trained for") : (shape, null);
    }

    /// <summary>
    /// Per layer, the numbers its KV cache keeps per token: <c>head_count_kv × (key_length + value_length)</c>, where a missing
    /// <c>head_count_kv</c> means one per head and a missing length is <c>embedding_length / head_count</c>. A hybrid model that names a
    /// <c>full_attention_interval</c> keeps a KV cache only on every interval-th layer (llama.cpp's <c>recurrent_layer_arr</c>).
    /// </summary>
    private static (long[]? Values, string? Reason) KvValues(GgufHeader header, int layers)
    {
        bool recurrent = header.Number(header.Key("ssm.state_size")) is > 0;
        long heads = header.Number(header.Key("attention.head_count")) ?? 0;
        IReadOnlyList<long>? kvHeads = header.PerLayer(header.Key("attention.head_count_kv"), layers) ?? (heads > 0 ? Enumerable.Repeat(heads, layers).ToArray() : null);
        if (kvHeads is null)
        {
            return recurrent ? (new long[layers], null) : (null, "the file does not say how many attention heads the model has");
        }

        long width = header.Number(header.Key("embedding_length")) ?? 0;
        long key = header.Number(header.Key("attention.key_length")) ?? (heads > 0 ? width / heads : 0);
        long value = header.Number(header.Key("attention.value_length")) ?? key;
        if (key <= 0)
        {
            return (null, "the file does not say how wide the model's attention heads are");
        }

        long interval = header.Number(header.Key("full_attention_interval")) ?? 0;
        long[] values = new long[layers];
        for (int layer = 0; layer < layers; layer++)
        {
            bool attends = interval <= 1 || (layer + 1) % interval == 0;
            values[layer] = attends ? kvHeads[layer] * (key + value) : 0;
        }

        return (values, null);
    }

    /// <summary>
    /// Per layer, its sliding window in tokens, or 0 for a layer that keeps the whole context. An explicit per-layer pattern is used
    /// when the file has one; otherwise the patterns llama.cpp itself assumes for the architectures it names (gpt-oss and Gemma 2:
    /// every other layer from the first; Gemma 3: five of every six; Cohere 2: three of every four). Any other architecture is taken
    /// to keep the whole context on every layer, which can only overstate the memory.
    /// </summary>
    private static long[] Windows(GgufHeader header, int layers)
    {
        long[] windows = new long[layers];
        if (header.Number(header.Key("attention.sliding_window")) is not { } window || window <= 0)
        {
            return windows;
        }

        object? given = header.Values.GetValueOrDefault(header.Key("attention.sliding_window_pattern"));
        long[] pattern = given is long[] listed && listed.Length == layers ? listed : [];
        long period = given is long every and > 1 ? every : (header.Text("general.architecture") ?? string.Empty) switch
        {
            "gpt-oss" or "gemma2" => 2,
            "gemma3" or "gemma3n" => 6,
            "cohere2" => 4,
            _ => 0,
        };
        for (int layer = 0; layer < layers; layer++)
        {
            bool sliding = pattern.Length == layers ? pattern[layer] != 0 : period > 0 && (layer + 1) % period != 0;
            windows[layer] = sliding ? window : 0;
        }

        return windows;
    }

    /// <summary>
    /// The fixed state of the layers without a KV cache in a model with state-space keys, for one sequence, as 32-bit floats:
    /// <c>state_size × inner_size + (conv_kernel − 1) × (inner_size + 2 × group_count × state_size)</c> per such layer.
    /// </summary>
    private static long Recurrent(GgufHeader header, long[] kv)
    {
        long state = header.Number(header.Key("ssm.state_size")) ?? 0;
        long inner = header.Number(header.Key("ssm.inner_size")) ?? 0;
        if (state <= 0 || inner <= 0)
        {
            return 0;
        }

        long kernel = Math.Max(1, header.Number(header.Key("ssm.conv_kernel")) ?? 1);
        long groups = Math.Max(1, header.Number(header.Key("ssm.group_count")) ?? 1);
        long perLayer = (state * inner) + ((kernel - 1) * (inner + (2 * groups * state)));
        return kv.Count(static values => values == 0) * perLayer * sizeof(float);
    }
}
