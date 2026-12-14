using System.Globalization;
using Ag1.Domain.Primitives;
using Ag1.Tools.Text;

namespace Ag1.Tools.Catalog;

/// <summary>Keeps what the model is shown within a tool's result budget (design spec P3.4 contract 8).</summary>
internal static class ResultText
{
    /// <summary>
    /// <paramref name="text"/> when it fits in <paramref name="budgetBytes"/>; otherwise its beginning and a
    /// closing line that names where the whole result is stored.
    /// </summary>
    public static string Fit(string text, int budgetBytes, Sha256Digest resultDigest)
    {
        int size = TextFile.ByteCount(text);
        if (size <= budgetBytes)
        {
            return text;
        }

        string closing = string.Create(CultureInfo.InvariantCulture, $"\n[cut: {size} bytes do not fit the result budget of {budgetBytes}; the whole result is stored as artifact {resultDigest}]");
        return TextFile.Prefix(text, Math.Max(budgetBytes - TextFile.ByteCount(closing), 0)) + closing;
    }
}
