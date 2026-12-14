namespace Ag1.Host.LocalModels.Fit;

/// <summary>How a model is loaded, as far as memory is concerned.</summary>
/// <param name="Context">The context length in tokens.</param>
/// <param name="GpuLayers">How many layers run on the graphics card: the last ones, as llama.cpp offloads them; the output head goes too when all do.</param>
/// <param name="CpuMoeLayers">How many layers, from the first, keep their experts in system memory (<c>--n-cpu-moe</c>); 0 for a dense model.</param>
/// <param name="Batch">The logical batch (<c>--batch-size</c>).</param>
/// <param name="UBatch">The physical batch (<c>--ubatch-size</c>), which sizes the compute buffers.</param>
/// <param name="Threads">The processor threads.</param>
/// <param name="KvCache">The KV cache's type: <c>f16</c>, <c>q8_0</c> or <c>q4_0</c>.</param>
/// <param name="FlashAttention">Whether flash attention is on, which spares the attention scores' buffer.</param>
internal sealed record FitChoice(int Context, int GpuLayers, int CpuMoeLayers, int Batch, int UBatch, int Threads, string KvCache, bool FlashAttention)
{
    /// <summary>The bytes the KV cache keeps per number for <paramref name="type"/>: f16 2; q8_0 34 per 32; q4_0 18 per 32 (ggml's block sizes).</summary>
    public static double BytesPerValue(string type) => type switch
    {
        "q8_0" => 34.0 / 32,
        "q4_0" => 18.0 / 32,
        "q5_0" => 22.0 / 32,
        "q5_1" => 24.0 / 32,
        "q4_1" => 20.0 / 32,
        "f32" => 4,
        _ => 2,
    };
}
