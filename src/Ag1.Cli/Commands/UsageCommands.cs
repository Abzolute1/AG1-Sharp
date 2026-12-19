using System.CommandLine;
using System.Globalization;
using Ag1.Cli.Terminal;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;

namespace Ag1.Cli.Commands;

/// <summary>
/// <c>ag1s usage</c> and <c>ag1s usage limit</c> (the cost meter of 2026-12-03): what the model requests used and cost, in a plain table
/// by session, day or model, and the owner's spend limits. A model without a known price shows its tokens and "no price", never a cost
/// of nothing.
/// </summary>
internal static class UsageCommands
{
    public static Command Create(CliContext context)
    {
        var session = new Option<string?>("--session") { Description = "One session, its subagents included; every session when left out." };
        var since = new Option<string?>("--since") { Description = "The first day counted, such as 2026-12-01; the first there is when left out." };
        var until = new Option<string?>("--until") { Description = "The last day counted; today when left out." };
        var by = new Option<string>("--by") { Description = "One row per session, day or model.", DefaultValueFactory = static _ => "session" };
        by.AcceptOnlyFromAmong("session", "day", "model");
        Option<bool> json = SessionCommands.JsonOption();
        var command = new Command("usage", "Show what the model requests used and cost: tokens, and the exact cost where the price is known.");
        foreach (Option option in (Option[])[session, since, until, by, json])
        {
            command.Options.Add(option);
        }

        command.SetAction((parsed, token) =>
        {
            SessionId? id = null;
            if (parsed.GetValue(session) is { } text)
            {
                if (!SessionId.TryParse(text, out SessionId named))
                {
                    context.Terminal.WriteError("ag1s: that is not a session id; 'ag1s session list' shows them.");
                    return Task.FromResult(ExitCodes.Usage);
                }

                id = named;
            }

            var request = new UsageReadBody(id, parsed.GetValue(since), parsed.GetValue(until));
            string rows = parsed.GetValue(by)!;
            bool asJson = parsed.GetValue(json);
            return Admin.WithHostAsync(context, start: true, async link =>
            {
                UsageBody usage = await link.CallAsync<UsageReadBody, UsageBody>(UiMethods.UsageRead, request, token).ConfigureAwait(false);
                if (asJson)
                {
                    Json.CliJson.Write(context.Terminal, Json.JsonMapping.Usage(usage), Json.CliJsonContext.Default.Usage);
                    return ExitCodes.Success;
                }

                return Show(context, Lines(usage, rows));
            }, token);
        });
        command.Subcommands.Add(Limit(context));
        return command;
    }

    /// <summary>The lines of the table: a header, one row per session, day or model, the total, and the limits.</summary>
    internal static IEnumerable<string> Lines(UsageBody usage, string by)
    {
        ArgumentNullException.ThrowIfNull(usage);
        yield return $"Usage from {usage.Since} to {usage.Until}";
        yield return Row(by switch { "day" => "Day", "model" => "Model", _ => "Session" }, "Requests", "Input", "Cached", "Written", "Output", "Reasoning", "Cost");
        IEnumerable<(string Name, UsageTotalBody Total)> rows = by switch
        {
            "day" => usage.Days.Select(static day => (day.Day, day.Total)),
            "model" => usage.Models.Select(static model => (model.Provider + " " + model.Model, model.Total)),
            _ => usage.Sessions.SelectMany(static session => (IEnumerable<(string, UsageTotalBody)>)[
                (session.SessionId.ToString(), session.Total),
                .. session.Subagents.Select(static child => ("  subagent " + child.SessionId, child.Total))]),
        };
        foreach ((string name, UsageTotalBody total) in rows)
        {
            yield return Line(name, total);
        }

        yield return Line("Total", usage.Total);
        if (usage.Total.Unpriced > 0)
        {
            yield return $"{Count(usage.Total.Unpriced)} request(s) went to a model with no known price: their tokens are counted, their cost is not.";
        }

        if (usage.Total.AtMost)
        {
            yield return "A cost marked 'at most' includes requests priced at a peak rate the provider may not have charged.";
        }

        foreach (string line in LimitLines(usage.Limits))
        {
            yield return line;
        }
    }

    /// <summary>The lines that state the limits and what today has cost.</summary>
    internal static IEnumerable<string> LimitLines(UsageLimitsBody limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        yield return $"Spend limits: per session {Money(limits.Session, limits.Currency) ?? "none"}, per day {Money(limits.Day, limits.Currency) ?? "none"}. Today so far: {Money(limits.SpentToday.Amount, limits.Currency)}"
            + (limits.UnpricedToday > 0 ? $", and {Count(limits.UnpricedToday)} request(s) with no known price." : ".");
    }

    private static Command Limit(CliContext context)
    {
        var session = new Option<string?>("--session") { Description = "The most one session, its subagents included, may spend, in US dollars, such as 5 or 12.50." };
        var day = new Option<string?>("--day") { Description = "The most every session together may spend in one day, in US dollars." };
        var noSession = new Option<bool>("--no-session-limit") { Description = "Remove the limit per session." };
        var noDay = new Option<bool>("--no-day-limit") { Description = "Remove the limit per day." };
        var command = new Command("limit", "Show the spend limits, or set them: a request that would start beyond a limit is not sent. There are none until you set one.");
        foreach (Option option in (Option[])[session, day, noSession, noDay])
        {
            command.Options.Add(option);
        }

        command.SetAction((parsed, token) => Admin.WithHostAsync(context, start: true, async link =>
        {
            bool changing = parsed.GetValue(session) is not null || parsed.GetValue(day) is not null || parsed.GetValue(noSession) || parsed.GetValue(noDay);
            if (parsed.GetValue(session) is { } bothSession && parsed.GetValue(day) is { } bothDay
                && !parsed.GetValue(noSession) && !parsed.GetValue(noDay))
            {
                // An explicit replacement of both limits can repair a file that cannot be read.
                UsageLimitsBody replaced = await link.CallAsync<UsageLimitSetBody, UsageLimitsBody>(UiMethods.UsageLimitSet, new UsageLimitSetBody(bothSession, bothDay), token).ConfigureAwait(false);
                return Show(context, LimitLines(replaced));
            }

            UsageLimitsBody now = await link.CallAsync<EmptyBody, UsageLimitsBody>(UiMethods.UsageLimitRead, new EmptyBody(), token).ConfigureAwait(false);
            if (changing)
            {
                // A limit not named keeps its value; one named "no" is removed.
                string? perSession = parsed.GetValue(noSession) ? null : parsed.GetValue(session) ?? now.Session;
                string? perDay = parsed.GetValue(noDay) ? null : parsed.GetValue(day) ?? now.Day;
                now = await link.CallAsync<UsageLimitSetBody, UsageLimitsBody>(UiMethods.UsageLimitSet, new UsageLimitSetBody(perSession, perDay), token).ConfigureAwait(false);
            }

            return Show(context, LimitLines(now));
        }, token));
        return command;
    }

    private static string Line(string name, UsageTotalBody total) =>
        Row(name, Count(total.Requests), Count(total.FreshInput), Count(total.CacheRead), Count(total.CacheWrite), Count(total.Output), Count(total.Reasoning), Cost(total));

    /// <summary>The cost of a total: exact where known, "at most" where bounded, and the requests with no price named, never "$0.00" for them.</summary>
    internal static string Cost(UsageTotalBody total)
    {
        ArgumentNullException.ThrowIfNull(total);
        string priced = string.Join(" + ", total.Costs.Select(static cost => Money(cost.Amount, cost.Currency)));
        if (priced.Length == 0)
        {
            return total.Unpriced > 0 ? "no price" : total.Free > 0 ? "free" : "-";
        }

        return (total.AtMost ? "at most " : string.Empty) + priced + (total.Unpriced > 0 ? " + no price" : string.Empty);
    }

    private static string? Money(string? amount, string currency) =>
        amount is null ? null : string.Equals(currency, "USD", StringComparison.Ordinal) ? "$" + amount : amount + " " + currency;

    private static string Count(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

    private static string Row(string name, string requests, string input, string cached, string written, string output, string reasoning, string cost) =>
        Sanitizer.Clean($"{name,-40} {requests,9} {input,13} {cached,13} {written,11} {output,11} {reasoning,11}  {cost}");

    private static int Show(CliContext context, IEnumerable<string> lines)
    {
        foreach (string line in lines)
        {
            context.Terminal.Write(line + "\n");
        }

        return ExitCodes.Success;
    }
}
