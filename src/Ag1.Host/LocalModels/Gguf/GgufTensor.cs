namespace Ag1.Host.LocalModels.Gguf;

/// <summary>One tensor as the header describes it: its name, its shape, its storage type and where its data begins.</summary>
/// <param name="Name">Its name, such as <c>blk.0.attn_q.weight</c>.</param>
/// <param name="Dimensions">Its dimensions, innermost first.</param>
/// <param name="Type">The ggml type its data is stored in.</param>
/// <param name="Offset">Where its data begins, from the start of the data section.</param>
/// <param name="Bytes">How many bytes its data takes, up to the next tensor's data (padding included).</param>
internal sealed record GgufTensor(string Name, IReadOnlyList<long> Dimensions, uint Type, long Offset, long Bytes)
{
    /// <summary>How many numbers it holds: the product of its dimensions.</summary>
    public long Elements => Dimensions.Aggregate(1L, static (product, dimension) => product * dimension);

    /// <summary>The layer it belongs to (<c>blk.N.</c>), or null for one outside the repeated layers.</summary>
    public int? Layer
    {
        get
        {
            if (!Name.StartsWith("blk.", StringComparison.Ordinal))
            {
                return null;
            }

            int dot = Name.IndexOf('.', 4);
            return dot > 4 && int.TryParse(Name.AsSpan(4, dot - 4), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int layer) ? layer : null;
        }
    }

    /// <summary>Whether it holds the experts of a mixture-of-experts layer (<c>ffn_*_exps</c>), which <c>--n-cpu-moe</c> can keep in system memory.</summary>
    public bool IsExperts => Name.Contains("_exps", StringComparison.Ordinal);
}
