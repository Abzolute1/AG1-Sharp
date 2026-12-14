using System.Text;
using System.Text.Json;

namespace Ag1.Kernel.GitHub;

/// <summary>
/// What people wrote on GitHub, as the model reads it (GitHub stage 2): without what a reader of the page never sees, where instructions
/// can hide. HTML comments are removed, an unclosed one to the end; so are zero-width characters and the controls that reorder text
/// (bidirectional embeddings, overrides and isolates). An author without write access to the repository, as GitHub's
/// <c>author_association</c> says, is marked, so the model weighs what they ask accordingly.
/// </summary>
internal static class GitHubPlain
{
    /// <summary>The note after an author's login when they have no write access.</summary>
    public const string Outside = " (no write access)";

    /// <summary>The associations that come with write access to the repository.</summary>
    private static readonly string[] Writers = ["OWNER", "MEMBER", "COLLABORATOR"];

    /// <summary><paramref name="text"/> without HTML comments, zero-width characters and reordering controls.</summary>
    public static string Clean(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var kept = new StringBuilder(text.Length);
        int index = 0;
        while (index < text.Length)
        {
            if (string.CompareOrdinal(text, index, "<!--", 0, 4) == 0)
            {
                int end = text.IndexOf("-->", index + 4, StringComparison.Ordinal);
                index = end < 0 ? text.Length : end + 3;
                continue;
            }

            char c = text[index];
            if (!Hidden(c))
            {
                kept.Append(c);
            }

            index++;
        }

        return kept.ToString();
    }

    /// <summary>Whether <paramref name="c"/> is invisible or reorders the text around it.</summary>
    public static bool Hidden(char c) => c is
        '­' or '͏' or '؜' or 'ᅟ' or 'ᅠ' or '឴' or '឵' or '᠎'
        or (>= '​' and <= '‏') or (>= '‪' and <= '‮') or (>= '⁠' and <= '⁤') or (>= '⁦' and <= '⁯')
        or 'ㅤ' or '﻿' or 'ﾠ';

    /// <summary>The author of <paramref name="item"/>: <c>@login</c>, marked when their association gives no write access.</summary>
    public static string Author(JsonElement item)
    {
        string login = item.ValueKind == JsonValueKind.Object && item.TryGetProperty("user", out JsonElement user) && user.ValueKind == JsonValueKind.Object
            && user.TryGetProperty("login", out JsonElement name) && name.ValueKind == JsonValueKind.String ? name.GetString()! : "?";
        string? association = item.ValueKind == JsonValueKind.Object && item.TryGetProperty("author_association", out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        return "@" + Clean(login) + (association is null || Writers.Contains(association, StringComparer.Ordinal) ? string.Empty : Outside);
    }
}
