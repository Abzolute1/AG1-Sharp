using System.Globalization;

namespace Ag1.LiveSmoke;

/// <summary>
/// Whether one request of a conversation is the one before it with turns appended, as the API's cache and its thinking-block check
/// need (the client side of scenario c): the model, tools, system, thinking and effort the same, and every message of the earlier
/// request the same, block for block, with every <c>cache_control</c> marker taken out. The first difference is named by its path in
/// the body, as the API's <c>input_transformations</c> name paths (<c>messages.3.content.1</c>).
/// </summary>
internal static class PrefixCheck
{
    /// <summary>The word for a request whose prefix is the earlier request's.</summary>
    public const string Stable = "stable";

    /// <summary><see cref="Stable"/>, or the first place where <paramref name="later"/> departs from <paramref name="earlier"/>.</summary>
    public static string Compare(RequestFacts earlier, RequestFacts later)
    {
        ArgumentNullException.ThrowIfNull(earlier);
        ArgumentNullException.ThrowIfNull(later);
        if (!string.Equals(earlier.Head, later.Head, StringComparison.Ordinal))
        {
            return "the head changed: model, tools, system, thinking or effort";
        }

        if (later.Messages.Count < earlier.Messages.Count)
        {
            return Invariant($"the history is shorter: {later.Messages.Count} messages after {earlier.Messages.Count}");
        }

        for (int index = 0; index < earlier.Messages.Count; index++)
        {
            MessageDigest before = earlier.Messages[index];
            MessageDigest after = later.Messages[index];
            string where = index == earlier.Messages.Count - 1 ? " (the earlier request's last message)" : string.Empty;
            if (!string.Equals(before.Role, after.Role, StringComparison.Ordinal))
            {
                return Invariant($"messages.{index} changed role from {before.Role} to {after.Role}{where}");
            }

            for (int block = 0; block < before.Blocks.Count; block++)
            {
                if (block >= after.Blocks.Count)
                {
                    return Invariant($"messages.{index}.content.{block} ({Kind(before.Blocks[block])}) was removed{where}");
                }

                if (!string.Equals(before.Blocks[block], after.Blocks[block], StringComparison.Ordinal))
                {
                    return Invariant($"messages.{index}.content.{block} ({Kind(before.Blocks[block])}) changed{where}");
                }
            }

            if (after.Blocks.Count > before.Blocks.Count)
            {
                return Invariant($"messages.{index}.content.{before.Blocks.Count} ({Kind(after.Blocks[before.Blocks.Count])}) was added to an earlier message{where}");
            }
        }

        return Stable;
    }

    private static string Kind(string block) => block[..block.IndexOf(':', StringComparison.Ordinal)];

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
