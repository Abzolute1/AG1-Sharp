using System.Security.Cryptography;
using System.Text;

namespace Ag1.Host.Providers;

/// <summary>
/// The profile id a model a provider lists, or a server on this PC serves, is chosen with (provider setup of 2026-12-03): derived
/// from the provider and the model's id the same way every time, so that a session's choice and the owner's on/off survive a restart
/// and a fresh list. An id that would be longer than a profile's keeps its start and ends with eight hex characters of its hash.
/// </summary>
internal static class ProfileIds
{
    private const int Max = 64;

    /// <summary>The id of <paramref name="model"/> of <paramref name="providerId"/>: the model's own when it begins with the provider's id, else both.</summary>
    public static string For(string providerId, string model)
    {
        ArgumentNullException.ThrowIfNull(providerId);
        string named = Clean(model);
        return Fit(named.StartsWith(providerId, StringComparison.Ordinal) ? named : providerId + "-" + named);
    }

    /// <summary>The id of a server on this PC that serves one model at a time: its kind and port.</summary>
    public static string ForServer(string kind, int port) => Fit(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"local-{kind}-{port}"));

    /// <summary>
    /// The text made of a profile id's letters: lower case, every other character '-', no run of two, none at either end.
    /// </summary>
    public static string Clean(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var clean = new StringBuilder(text.Length);
        foreach (char c in text.ToLowerInvariant())
        {
            char kept = char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '.' or '_' ? c : '-';
            if (kept == '-' && clean.Length > 0 && clean[^1] == '-')
            {
                continue;
            }

            clean.Append(kept);
        }

        string result = clean.ToString().Trim('-', '.');
        return result.Length == 0 ? "model" : result;
    }

    private static string Fit(string id)
    {
        if (id.Length <= Max)
        {
            return id;
        }

        string hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(id)))[..8];
        return id[..(Max - 9)].TrimEnd('-', '.') + "-" + hash;
    }
}
