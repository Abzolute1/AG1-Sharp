namespace Ag1.Domain.Primitives;

/// <summary>Strict lowercase hexadecimal decoding. Uppercase digits are rejected so every value has one text form.</summary>
internal static class LowerHex
{
    /// <summary>Decodes <paramref name="hex"/> into <paramref name="destination"/>; the lengths must match exactly.</summary>
    public static bool TryDecode(ReadOnlySpan<char> hex, Span<byte> destination)
    {
        if (hex.Length != destination.Length * 2)
        {
            return false;
        }

        for (int i = 0; i < destination.Length; i++)
        {
            int high = Nibble(hex[i * 2]);
            int low = Nibble(hex[(i * 2) + 1]);
            if ((high | low) < 0)
            {
                return false;
            }

            destination[i] = (byte)((high << 4) | low);
        }

        return true;
    }

    private static int Nibble(char c) => c switch
    {
        >= '0' and <= '9' => c - '0',
        >= 'a' and <= 'f' => c - 'a' + 10,
        _ => -1,
    };
}
