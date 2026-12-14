namespace Ag1.Host.LocalModels.Fit;

/// <summary>
/// The memory a model needs when loaded one way: an estimate of what llama.cpp allocates, erring high. In bytes, with
/// <c>g</c> = <see cref="FitChoice.GpuLayers"/> (the last <c>g</c> layers), <c>m</c> = <see cref="FitChoice.CpuMoeLayers"/> (the first
/// <c>m</c> layers' experts), <c>n</c> layers, <c>ub</c> the physical batch and <c>ctx</c> the context:
/// <list type="bullet">
/// <item><description>KV cache of a layer: <c>kv_values_per_token × tokens × bytes_per_value(type)</c>, where tokens is <c>ctx</c>, or
/// <c>min(ctx, window + ub)</c> for a sliding-window layer; it lives where its layer runs;</description></item>
/// <item><description>recurrent state: the shape's fixed bytes, shared out as the layers are (<c>× g / n</c> on the graphics card);</description></item>
/// <item><description>compute buffers, on the graphics card when any layer is there, else in system memory:
/// <c>ub × vocabulary × 4</c> (the logits) <c>+ ub × embedding × 4 × 8</c> (activations) <c>+ ub × ctx × heads × 4</c> without flash
/// attention (the attention scores of one layer);</description></item>
/// <item><description>graphics card: the weights of its layers less the experts kept back, their KV cache, the output head when
/// <c>g = n</c>, and the compute buffers;</description></item>
/// <item><description>system memory: the token embeddings and everything else outside the layers, the other layers whole, the experts
/// kept back, the output head when <c>g &lt; n</c>, and their KV cache.</description></item>
/// </list>
/// </summary>
internal static class FitMemory
{
    /// <summary>The activations' share of the compute buffers, per token of the physical batch and number of the model's width.</summary>
    private const long ActivationFactor = 4 * 8;

    /// <summary>What <paramref name="shape"/> loaded as <paramref name="choice"/> needs.</summary>
    public static FitNeed Of(ModelShape shape, FitChoice choice)
    {
        ArgumentNullException.ThrowIfNull(shape);
        ArgumentNullException.ThrowIfNull(choice);
        int layers = shape.Layers;
        int onGpu = Math.Clamp(choice.GpuLayers, 0, layers);
        int keptBack = Math.Clamp(choice.CpuMoeLayers, 0, layers);
        double perValue = FitChoice.BytesPerValue(choice.KvCache);
        long gpu = 0;
        long cpu = shape.InputBytes;
        long kv = 0;
        for (int layer = 0; layer < layers; layer++)
        {
            bool there = layer >= layers - onGpu;
            long experts = layer < keptBack ? shape.ExpertBytes[layer] : 0;
            long window = shape.SlidingWindow[layer];
            long tokens = window > 0 ? Math.Min(choice.Context, window + choice.UBatch) : choice.Context;
            long cache = (long)Math.Ceiling(shape.KvValuesPerToken[layer] * tokens * perValue);
            kv += cache;
            if (there)
            {
                gpu += shape.LayerBytes[layer] - experts + cache;
                cpu += experts;
            }
            else
            {
                cpu += shape.LayerBytes[layer] + cache;
            }
        }

        long recurrentOnGpu = layers == 0 ? 0 : shape.RecurrentBytes * onGpu / layers;
        kv += shape.RecurrentBytes;
        gpu += recurrentOnGpu;
        cpu += shape.RecurrentBytes - recurrentOnGpu;
        if (onGpu == layers)
        {
            gpu += shape.OutputBytes;
        }
        else
        {
            cpu += shape.OutputBytes;
        }

        long compute = Compute(shape, choice);
        if (onGpu > 0)
        {
            gpu += compute;
        }
        else
        {
            cpu += compute;
        }

        return new FitNeed(gpu, cpu, shape.WeightBytes, kv, compute);
    }

    /// <summary>The compute buffers: the logits, the activations and, without flash attention, one layer's attention scores.</summary>
    public static long Compute(ModelShape shape, FitChoice choice)
    {
        ArgumentNullException.ThrowIfNull(shape);
        ArgumentNullException.ThrowIfNull(choice);
        long ub = choice.UBatch;
        long scores = choice.FlashAttention ? 0 : ub * choice.Context * shape.Heads * 4;
        return (ub * shape.Vocabulary * 4) + (ub * shape.Embedding * ActivationFactor) + scores;
    }
}
