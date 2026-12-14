namespace Ag1.Host.LocalModels;

/// <summary>
/// A local model's name as a person reads it (2026-12-03), from what its file says of itself (<c>general.name</c>): the family and its
/// version apart, then the size, as in "Qwen 3.6 35B-A3B" for <c>Qwen3.6-35B-A3B</c>. A name that already has a space is the
/// publisher's own wording and is kept; nothing is guessed beyond spacing.
/// </summary>
internal static class ModelNames
{
    /// <summary><paramref name="name"/> in words; the same text when it cannot be read so.</summary>
    public static string Readable(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        string trimmed = name.Trim();
        if (trimmed.Length == 0 || trimmed.Contains(' ', StringComparison.Ordinal))
        {
            return trimmed;
        }

        List<string> parts = [.. trimmed.Split('-', StringSplitOptions.RemoveEmptyEntries)];
        if (parts.Count == 0)
        {
            return trimmed;
        }

        // "Qwen3.6" is a family and its version: they are two words.
        string first = parts[0];
        int digit = first.AsSpan().IndexOfAnyInRange('0', '9');
        List<string> words = digit > 0 && first[..digit].All(char.IsLetter) ? [first[..digit], first[digit..]] : [first];
        parts.RemoveAt(0);

        // "Llama-3.1-8B": a version on its own comes next to the family.
        if (words.Count == 1 && parts.Count > 0 && IsVersion(parts[0]))
        {
            words.Add(parts[0]);
            parts.RemoveAt(0);
        }

        return parts.Count == 0 ? string.Join(' ', words) : string.Join(' ', words) + " " + string.Join('-', parts);
    }

    private static bool IsVersion(string part) => part.Length > 0 && char.IsAsciiDigit(part[0]) && part.All(static letter => char.IsAsciiDigit(letter) || letter == '.');
}
