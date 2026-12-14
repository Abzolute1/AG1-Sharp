namespace Ag1.Host.LocalModels.Fit;

/// <summary>What a model loaded one way needs, in bytes.</summary>
/// <param name="Gpu">On the graphics card: its layers' weights, their KV cache, the output head when all layers are there, and the compute buffers.</param>
/// <param name="Cpu">In system memory: the token embeddings, the rest of the weights and their KV cache.</param>
/// <param name="Weights">All the weights.</param>
/// <param name="Kv">The KV cache and recurrent state, wherever they are.</param>
/// <param name="Compute">The compute buffers.</param>
internal sealed record FitNeed(long Gpu, long Cpu, long Weights, long Kv, long Compute)
{
    /// <summary>Everything.</summary>
    public long Total => Gpu + Cpu;
}
