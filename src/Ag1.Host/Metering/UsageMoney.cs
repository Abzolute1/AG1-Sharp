using System.Globalization;
using Ag1.Domain.Errors;

namespace Ag1.Host.Metering;

/// <summary>
/// Amounts of the cost meter (2026-12-03): whole millionths of a millionth of a currency ("picos"), written as exact decimals, and the
/// owner's spend limits read from plain decimals.
/// </summary>
internal static class UsageMoney
{
    /// <summary>Picos in one unit of a currency.</summary>
    public const long PicosPerUnit = 1_000_000_000_000L;

    /// <summary>The largest limit the owner may set, in units of the currency.</summary>
    public const decimal MaxLimit = 1_000_000m;

    /// <summary>The exact decimal of <paramref name="picos"/>: at least two decimals, more only where the amount has them (<c>0.004213</c>, <c>12.50</c>).</summary>
    public static string Amount(long picos)
    {
        decimal units = picos / (decimal)PicosPerUnit;
        string text = units.ToString("0.00##########", CultureInfo.InvariantCulture);
        return text;
    }

    /// <summary>The amount for a person: <c>$12.50</c> in US dollars, else the amount and the code (<c>12.50 EUR</c>).</summary>
    public static string Shown(long picos, string currency) =>
        string.Equals(currency, "USD", StringComparison.Ordinal) ? "$" + Amount(picos) : Amount(picos) + " " + currency;

    /// <summary>A limit the owner wrote, in picos: a decimal above 0 and at most <see cref="MaxLimit"/>, with at most two decimals.</summary>
    /// <exception cref="MalformedValueException">The text is not such a decimal.</exception>
    public static long Limit(string text, string what)
    {
        ArgumentNullException.ThrowIfNull(text);
        string trimmed = text.Trim().TrimStart('$');
        if (!decimal.TryParse(trimmed, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal amount)
            || amount <= 0 || amount > MaxLimit || decimal.Round(amount, 2) != amount)
        {
            throw new MalformedValueException(ErrorCodes.TextMalformed, $"The {what} limit is an amount in US dollars above 0 and at most {MaxLimit:0}, with at most two decimals, such as 5 or 12.50.");
        }

        return (long)(amount * PicosPerUnit);
    }
}
