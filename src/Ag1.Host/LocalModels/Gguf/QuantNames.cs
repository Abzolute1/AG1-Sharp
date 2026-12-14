using System.Text.RegularExpressions;

namespace Ag1.Host.LocalModels.Gguf;

/// <summary>
/// The name of a model file's quantisation: the label in its file name when it has one (so Unsloth's <c>UD-Q4_K_XL</c> stays as its
/// publisher named it), else the name of <c>general.file_type</c> as llama.cpp's <c>llama_ftype</c> numbers it.
/// </summary>
internal static partial class QuantNames
{
    private static readonly Dictionary<long, string> FileTypes = new()
    {
        [0] = "F32",
        [1] = "F16",
        [2] = "Q4_0",
        [3] = "Q4_1",
        [7] = "Q8_0",
        [8] = "Q5_0",
        [9] = "Q5_1",
        [10] = "Q2_K",
        [11] = "Q3_K_S",
        [12] = "Q3_K_M",
        [13] = "Q3_K_L",
        [14] = "Q4_K_S",
        [15] = "Q4_K_M",
        [16] = "Q5_K_S",
        [17] = "Q5_K_M",
        [18] = "Q6_K",
        [19] = "IQ2_XXS",
        [20] = "IQ2_XS",
        [21] = "Q2_K_S",
        [22] = "IQ3_XS",
        [23] = "IQ3_XXS",
        [24] = "IQ1_S",
        [25] = "IQ4_NL",
        [26] = "IQ3_S",
        [27] = "IQ3_M",
        [28] = "IQ2_S",
        [29] = "IQ2_M",
        [30] = "IQ4_XS",
        [31] = "IQ1_M",
        [32] = "BF16",
        [36] = "TQ1_0",
        [37] = "TQ2_0",
        [38] = "MXFP4",
    };

    /// <summary>The quantisation of a file named <paramref name="fileName"/> whose header gives <paramref name="fileType"/>; null when neither says.</summary>
    public static string? Of(string fileName, long? fileType)
    {
        Match label = Label().Match(Path.GetFileNameWithoutExtension(fileName));
        if (label.Success)
        {
            return label.Value.ToUpperInvariant();
        }

        return fileType is { } type && FileTypes.TryGetValue(type, out string? name) ? name : null;
    }

    /// <summary>A quantisation label as publishers write them in file names: Q4_K_M, UD-Q4_K_XL, IQ3_XXS, Q8_0, F16, BF16, MXFP4.</summary>
    [GeneratedRegex(@"(?<![A-Za-z0-9])(?:UD-)?(?:I?Q[1-8]_(?:K(?:_[A-Z]{1,2})?|[0-9](?:_[A-Z]{1,2})?|[A-Z]{1,3})|Q[1-8]_K|BF16|F16|F32|MXFP4|TQ[12]_0)(?![A-Za-z0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1_000)]
    private static partial Regex Label();
}
