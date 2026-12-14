using System.Globalization;
using Ag1.Contracts.Ipc;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// Money and tokens in the words Usage and cost shows them in. A known price is shown as its amount ("$4.21", "$0.0042", never
/// "$0.00"), with "at most" where the Host says the amount is an upper bound; requests whose model has no known price say "No price"
/// beside their tokens, never a cost of nothing; requests to a model on the owner's own server are "Free". The exact amount the Host
/// gave is kept for the screen reader and the tooltip.
/// </summary>
public static class UsageFigures
{
    /// <summary>An amount for a person: "$4.21" in US dollars, in cents from a cent up, up to four decimals below a cent, else "12.50 EUR".</summary>
    public static string Money(UsageCostBody cost)
    {
        ArgumentNullException.ThrowIfNull(cost);
        decimal amount = Parse(cost.Amount);
        string figure = amount switch
        {
            >= 0.01m => decimal.Round(amount, 2, MidpointRounding.AwayFromZero).ToString("#,0.00", CultureInfo.InvariantCulture),
            > 0m when decimal.Round(amount, 4, MidpointRounding.AwayFromZero) == 0m => "0.0001",
            _ => decimal.Round(amount, 4, MidpointRounding.AwayFromZero).ToString("0.00##", CultureInfo.InvariantCulture),
        };
        string shown = Symbol(cost.Currency) is { } symbol ? symbol + figure : figure + " " + cost.Currency;
        return amount > 0m && decimal.Round(amount, 4, MidpointRounding.AwayFromZero) == 0m ? "under " + shown : shown;
    }

    /// <summary>The amount exactly as the Host gave it: "$0.004213".</summary>
    public static string Exact(UsageCostBody cost)
    {
        ArgumentNullException.ThrowIfNull(cost);
        return Symbol(cost.Currency) is { } symbol ? symbol + cost.Amount : cost.Amount + " " + cost.Currency;
    }

    /// <summary>A limit for a person, in the currency of the limits: "$5.00".</summary>
    public static string Limit(string amount, string currency) => Money(new UsageCostBody(currency, amount, 0));

    /// <summary>What some requests cost, in one short phrase: "$4.21", "at most $4.21", "No price", "Free".</summary>
    public static string Cost(UsageTotalBody total)
    {
        ArgumentNullException.ThrowIfNull(total);
        UsageCostBody[] priced = [.. total.Costs.Where(static cost => cost.Picos > 0)];
        if (priced.Length > 0)
        {
            string money = string.Join(" + ", priced.Select(Money));
            return total.AtMost ? "at most " + money : money;
        }

        return total.Unpriced > 0 ? "No price" : "Free";
    }

    /// <summary>What <see cref="Cost"/> leaves out, quietly: "3 with no price", "all on your own server"; empty when nothing.</summary>
    public static string CostNote(UsageTotalBody total)
    {
        ArgumentNullException.ThrowIfNull(total);
        bool priced = total.Costs.Any(static cost => cost.Picos > 0);
        return priced && total.Unpriced > 0 ? Count(total.Unpriced) + (total.Unpriced == 1 ? " request" : " requests") + " with no price" : string.Empty;
    }

    /// <summary>The cost exactly, for a screen reader: "exactly $0.004213", "at most $4.213456", "no price known", "free".</summary>
    public static string CostSpoken(UsageTotalBody total)
    {
        ArgumentNullException.ThrowIfNull(total);
        UsageCostBody[] priced = [.. total.Costs.Where(static cost => cost.Picos > 0)];
        string spoken = priced.Length == 0
            ? (total.Unpriced > 0 ? "no price known" : "free")
            : (total.AtMost ? "at most " : "exactly ") + string.Join(" and ", priced.Select(Exact));
        string note = CostNote(total);
        return note.Length > 0 ? spoken + ", " + note : spoken;
    }

    /// <summary>Tokens, short: "9,876", "12.3k", "845k", "1.23M", "2.40B"; exact under ten thousand.</summary>
    public static string Tokens(long value) => value switch
    {
        < 10_000 => Count(value),
        < 100_000 => Format(value / 1_000.0, 1) + "k",
        < 1_000_000 => Format(value / 1_000.0, 0) + "k",
        < 10_000_000 => Format(value / 1_000_000.0, 2) + "M",
        < 100_000_000 => Format(value / 1_000_000.0, 1) + "M",
        < 1_000_000_000 => Format(value / 1_000_000.0, 0) + "M",
        _ => Format(value / 1_000_000_000.0, 2) + "B",
    };

    /// <summary>A count with its thousands grouped: "1,204,331".</summary>
    public static string Count(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>The sign of a currency the page writes before the amount; null for one written by its code after it.</summary>
    private static string? Symbol(string currency) => currency switch
    {
        "USD" => "$",
        "EUR" => "€",
        "GBP" => "£",
        _ => null,
    };

    private static decimal Parse(string amount) =>
        decimal.TryParse(amount, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out decimal value) ? value : 0m;

    /// <summary>Rounds down, so that a short figure never claims more than was used.</summary>
    private static string Format(double value, int decimals)
    {
        double scale = Math.Pow(10, decimals);
        return (Math.Floor(value * scale) / scale).ToString("F" + decimals.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
    }
}
