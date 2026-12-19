using System.Globalization;
using Ag1.Contracts.Ipc;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// The owner's spend limits (Models → Usage and cost): the most one session, its subagents included, and every session together in one
/// day may spend, each a field in the currency of the limits that saves when it is left or Enter is pressed; an empty field is no limit.
/// Under them, today's spending against the day limit in words, and the requests of today that have no price and so are not in it.
/// </summary>
public sealed partial class SpendLimits : ObservableObject
{
    /// <summary>What the Host holds; null before the first read.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Currency), nameof(CurrencyWords), nameof(Today), nameof(SessionSet), nameof(DaySet))]
    public partial UsageLimitsBody? Body { get; private set; }

    /// <summary>What the per-session field holds.</summary>
    [ObservableProperty]
    public partial string SessionText { get; set; } = string.Empty;

    /// <summary>What the per-day field holds.</summary>
    [ObservableProperty]
    public partial string DayText { get; set; } = string.Empty;

    /// <summary>The currency of the limits: "USD".</summary>
    public string Currency => Body?.Currency ?? "USD";

    /// <summary>The currency in words, beside the fields: "US dollars".</summary>
    public string CurrencyWords => Currency switch
    {
        "USD" => "US dollars",
        "EUR" => "euros",
        "GBP" => "pounds sterling",
        _ => Currency,
    };

    /// <summary>The per-session limit set, in words: "$10.00"; empty for none.</summary>
    public string SessionSet => Body?.Session is { } limit ? UsageFigures.Limit(limit, Currency) : string.Empty;

    /// <summary>The per-day limit set, in words; empty for none.</summary>
    public string DaySet => Body?.Day is { } limit ? UsageFigures.Limit(limit, Currency) : string.Empty;

    /// <summary>
    /// Today's spending in words: "Today so far: $1.24 of the $5.00 day limit, 25%." Then any of today's requests with no price, which
    /// it does not count.
    /// </summary>
    public string Today
    {
        get
        {
            if (Body is not { } body)
            {
                return string.Empty;
            }

            bool spent = body.SpentToday.Picos > 0;
            decimal limit = body.Day is { } day ? Parse(day) ?? 0m : 0m;
            string set = limit > 0 ? UsageFigures.Limit(body.Day!, body.Currency) : string.Empty;
            string words = (limit > 0, spent) switch
            {
                (true, true) => "Today so far: " + UsageFigures.Money(body.SpentToday) + " of the " + set + " day limit, " + Share(body.SpentToday.Amount, limit) + ".",
                (true, false) => "Nothing spent yet today of the " + set + " day limit.",
                (false, true) => "Today so far: " + UsageFigures.Money(body.SpentToday) + ". There is no day limit.",
                (false, false) => "Nothing spent yet today. There is no day limit.",
            };
            if (body.UnpricedToday > 0)
            {
                words += " " + UsageFigures.Count(body.UnpricedToday) + (body.UnpricedToday == 1 ? " request today has" : " requests today have") + " no known price, so " + (body.UnpricedToday == 1 ? "it is" : "they are") + " not counted against the limits.";
            }

            return words;
        }
    }

    /// <summary>Takes the Host's limits; the fields show what it holds.</summary>
    public void Take(UsageLimitsBody body)
    {
        ArgumentNullException.ThrowIfNull(body);
        Body = body;
        SessionText = Shown(body.Session);
        DayText = Shown(body.Day);
    }

    /// <summary>Refresh totals without discarding edits which have not yet been sent.</summary>
    public void Refresh(UsageLimitsBody body)
    {
        ArgumentNullException.ThrowIfNull(body);
        bool sessionEdited = !string.Equals(SessionText, Shown(Body?.Session), StringComparison.Ordinal);
        bool dayEdited = !string.Equals(DayText, Shown(Body?.Day), StringComparison.Ordinal);
        Body = body;
        if (!sessionEdited)
        {
            SessionText = Shown(body.Session);
        }

        if (!dayEdited)
        {
            DayText = Shown(body.Day);
        }
    }

    /// <summary>Whether a field differs from what the Host holds, so leaving it saves both.</summary>
    public bool Edited => !string.Equals(Normal(SessionText), Normal(Shown(Body?.Session)), StringComparison.Ordinal)
        || !string.Equals(Normal(DayText), Normal(Shown(Body?.Day)), StringComparison.Ordinal);

    /// <summary>
    /// Parses a USD amount. Only a truly empty field removes a limit. A single comma with one or two trailing digits is decimal.
    /// </summary>
    public static bool TryRead(string text, out string? limit)
    {
        ArgumentNullException.ThrowIfNull(text);
        string trimmed = text.Trim();
        limit = null;
        if (trimmed.Length == 0)
        {
            return true;
        }

        if (trimmed.StartsWith('$'))
        {
            trimmed = trimmed[1..].TrimStart();
        }

        if (trimmed.Length is 0 or > 32 || !AmountFormat().IsMatch(trimmed))
        {
            return false;
        }

        int comma = trimmed.IndexOf(',', StringComparison.Ordinal);
        trimmed = comma >= 0 && trimmed.Length - comma <= 3
            ? trimmed.Replace(',', '.')
            : trimmed.Replace(",", string.Empty, StringComparison.Ordinal);
        if (!decimal.TryParse(trimmed, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal amount)
            || amount <= 0 || amount > 1_000_000m || decimal.Round(amount, 2) != amount)
        {
            return false;
        }

        limit = amount.ToString("0.00", CultureInfo.InvariantCulture);
        return true;
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"\A(?:[0-9]+(?:[.,][0-9]{1,2})?|[1-9][0-9]{0,2}(?:,[0-9]{3})+(?:\.[0-9]{1,2})?|\.[0-9]{1,2})\z", System.Text.RegularExpressions.RegexOptions.CultureInvariant, 1000)]
    private static partial System.Text.RegularExpressions.Regex AmountFormat();

    private static string Shown(string? limit) => limit is { } set && Parse(set) is { } amount ? amount.ToString("0.00", CultureInfo.InvariantCulture) : string.Empty;

    private static string Normal(string text) => TryRead(text, out string? limit) ? limit ?? string.Empty : text.Trim();

    private static decimal? Parse(string text) =>
        decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal value) ? value : null;

    private static string Share(string spent, decimal limit) =>
        ((int)Math.Floor((Parse(spent) ?? 0m) / limit * 100m)).ToString(CultureInfo.InvariantCulture) + "%";
}
