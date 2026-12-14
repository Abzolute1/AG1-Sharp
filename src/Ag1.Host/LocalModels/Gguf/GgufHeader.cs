using System.Globalization;

namespace Ag1.Host.LocalModels.Gguf;

/// <summary>
/// What a GGUF file's header says, read without its weights: the format version, the metadata whose values are small (numbers,
/// text, and numeric arrays of at most <see cref="GgufReader.MaxKeptArray"/> elements), how long each large array is, and the tensors.
/// </summary>
/// <param name="Version">The format version: 2 or 3.</param>
/// <param name="Values">The metadata kept: <see cref="long"/>, <see cref="double"/>, <see cref="bool"/>, <see cref="string"/> or <c>long[]</c>.</param>
/// <param name="ArrayLengths">The length of every array, kept or not, by key.</param>
/// <param name="Tensors">The tensors, in the order the header lists them.</param>
/// <param name="DataStart">Where the data section begins.</param>
internal sealed record GgufHeader(int Version, IReadOnlyDictionary<string, object> Values, IReadOnlyDictionary<string, long> ArrayLengths, IReadOnlyList<GgufTensor> Tensors, long DataStart)
{
    /// <summary>The text value of <paramref name="key"/>, or null.</summary>
    public string? Text(string key) => Values.TryGetValue(key, out object? value) ? value as string : null;

    /// <summary>The whole-number value of <paramref name="key"/>, or null; a one-element array counts as its element.</summary>
    public long? Number(string key) => Values.TryGetValue(key, out object? value)
        ? value switch
        {
            long whole => whole,
            bool flag => flag ? 1 : 0,
            long[] { Length: > 0 } array when array.Distinct().Count() == 1 => array[0],
            _ => null,
        }
        : null;

    /// <summary>The value of <paramref name="key"/> as a fraction, or null.</summary>
    public double? Fraction(string key) => Values.TryGetValue(key, out object? value)
        ? value switch
        {
            double fraction => fraction,
            long whole => whole,
            _ => null,
        }
        : null;

    /// <summary>The per-layer values of <paramref name="key"/>: its array, or its one value for each of <paramref name="layers"/> layers; null when absent.</summary>
    public IReadOnlyList<long>? PerLayer(string key, int layers) => Values.TryGetValue(key, out object? value)
        ? value switch
        {
            long[] array when array.Length == layers => array,
            long whole => Enumerable.Repeat(whole, layers).ToArray(),
            _ => null,
        }
        : null;

    /// <summary>The metadata key of the model's own architecture, such as <c>llama.context_length</c>.</summary>
    public string Key(string suffix) => (Text("general.architecture") ?? "unknown") + "." + suffix;

    /// <summary>A short description for a log or a test failure.</summary>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"GGUF v{Version}, {Values.Count} values, {Tensors.Count} tensors");
}
