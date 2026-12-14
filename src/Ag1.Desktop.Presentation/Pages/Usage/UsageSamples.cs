using System.Globalization;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// The scripted answers of Models → Usage and cost: a day of four models (one priced exactly, one priced "at most", one on the owner's
/// own server and so free, one with no known price), three sessions of which one ran two subagents, and limits of $10.00 a session and
/// $25.00 a day. A week counts five such days and a month fourteen. Setting the limits keeps them, as the Host does.
/// </summary>
public static class UsageSamples
{
    /// <summary>The session that ran two subagents.</summary>
    public static SessionId SignIn { get; } = SessionId.FromValue(0x0193_5A10_0000_0001);

    /// <summary>A session priced "at most".</summary>
    public static SessionId Release { get; } = SessionId.FromValue(0x0193_5A10_0000_0002);

    /// <summary>A session on the owner's own server and a model with no price.</summary>
    public static SessionId Notes { get; } = SessionId.FromValue(0x0193_5A10_0000_0003);

    /// <summary>The first subagent of <see cref="SignIn"/>, which the session list names.</summary>
    public static SessionId Tests { get; } = SessionId.FromValue(0x0193_5A10_0000_0004);

    /// <summary>The second subagent of <see cref="SignIn"/>, which the session list does not name.</summary>
    public static SessionId Reviewer { get; } = SessionId.FromValue(0x0193_5A10_0000_0005);

    /// <summary>One day's usage, per model.</summary>
    public static IReadOnlyList<UsageModelBody> Models { get; } =
    [
        new("anthropic", "claude-opus-5-5", Total(42, 182_340, 3_412_800, 241_600, 96_420, 31_200, "6.842145"), "Opus 5.5", "Anthropic"),
        new("openai", "gpt-5.5", Total(9, 48_200, 210_000, 0, 22_800, 14_100, "0.9123", atMost: true), "GPT-5.5", "OpenAI"),
        new("local", "Qwen3.6-35B-A3B", Total(17, 96_000, 0, 0, 41_300, 12_000, null, free: 17), "Qwen3.6-35B-A3B", "This PC"),
        new("openrouter", "moonshot-kimi-k3", Total(3, 12_400, 0, 0, 3_100, 0, null, unpriced: 3), "moonshot-kimi-k3", "OpenRouter"),
    ];

    /// <summary>One day's usage, per session.</summary>
    public static IReadOnlyList<UsageSessionBody> Sessions { get; } =
    [
        new(SignIn, Total(30, 120_400, 2_610_000, 180_200, 70_100, 22_000, "5.120300"), Total(14, 60_000, 1_400_000, 120_000, 31_000, 9_000, "3.0100"),
            [new(Tests, Total(10, 40_400, 810_000, 40_200, 25_100, 8_000, "1.4003")), new(Reviewer, Total(6, 20_000, 400_000, 20_000, 14_000, 5_000, "0.7100"))]),
        new(Release, Total(21, 110_140, 1_012_800, 61_400, 49_120, 23_300, "2.634145", atMost: true), Total(21, 110_140, 1_012_800, 61_400, 49_120, 23_300, "2.634145", atMost: true), []),
        new(Notes, Total(20, 108_400, 0, 0, 44_400, 12_000, null, unpriced: 3, free: 17), Total(20, 108_400, 0, 0, 44_400, 12_000, null, unpriced: 3, free: 17), []),
    ];

    /// <summary>One day's usage in all.</summary>
    public static UsageTotalBody Day { get; } = Total(71, 338_940, 3_622_800, 241_600, 163_620, 57_300, "7.754445", unpriced: 3, free: 17, atMost: true);

    /// <summary>The limits.</summary>
    public static UsageLimitsBody Limits { get; } = new("USD", Cost("7.754445"), 3, Session: "10.00", Day: "25.00");

    /// <summary>The session list, for the sessions' titles.</summary>
    public static SessionListBody SessionList { get; } = new(
    [
        new SessionInfoBody(SignIn, WorkspaceId.FromValue(1), "open", false, Title: "Fix the sign-in page and its tests"),
        new SessionInfoBody(Release, WorkspaceId.FromValue(1), "open", false, Title: "Plan the December release"),
        new SessionInfoBody(Notes, WorkspaceId.FromValue(2), "open", false, Title: "Summarise the meeting notes"),
        new SessionInfoBody(Tests, WorkspaceId.FromValue(1), "open", false, Title: "Write the missing tests"),
    ]);

    /// <summary>What some requests used and cost; <paramref name="amount"/> null for none priced.</summary>
    public static UsageTotalBody Total(long requests, long fresh, long read, long write, long output, long reasoning, string? amount, long unpriced = 0, long free = 0, bool atMost = false) =>
        new(requests, fresh, read, write, output, reasoning, amount is null ? [] : [Cost(amount)], unpriced, free, atMost);

    /// <summary>An amount in US dollars.</summary>
    public static UsageCostBody Cost(string amount) =>
        new("USD", amount, (long)(decimal.Parse(amount, CultureInfo.InvariantCulture) * 1_000_000_000_000m));

    /// <summary>Gives <paramref name="calls"/> the answers of the usage page.</summary>
    public static void Install(SampleSettingsCalls calls)
    {
        ArgumentNullException.ThrowIfNull(calls);
        UsageLimitsBody limits = Limits;
        var gate = new Lock();
        UsageLimitsBody Now()
        {
            lock (gate)
            {
                return limits;
            }
        }

        _ = calls
            .On<UsageReadBody, UsageBody>(UiMethods.UsageRead, body =>
            {
                int days = body.Since is { } since && body.Until is { } until
                    ? DateOnly.ParseExact(until, "yyyy-MM-dd", CultureInfo.InvariantCulture).DayNumber - DateOnly.ParseExact(since, "yyyy-MM-dd", CultureInfo.InvariantCulture).DayNumber + 1
                    : 1;
                int times = days <= 1 ? 1 : days <= 7 ? 5 : 14;
                return new UsageBody(
                    body.Since ?? "2026-12-03",
                    body.Until ?? "2026-12-03",
                    Times(Day, times),
                    [.. Sessions.Select(session => session with { Total = Times(session.Total, times), Own = Times(session.Own, times), Subagents = [.. session.Subagents.Select(sub => sub with { Total = Times(sub.Total, times) })] })],
                    [new UsageDayBody(body.Until ?? "2026-12-03", Day)],
                    [.. Models.Select(model => model with { Total = Times(model.Total, times) })],
                    Now());
            })
            .On<EmptyBody, UsageLimitsBody>(UiMethods.UsageLimitRead, _ => Now())
            .On<UsageLimitSetBody, UsageLimitsBody>(UiMethods.UsageLimitSet, body =>
            {
                lock (gate)
                {
                    limits = limits with { Session = body.Session, Day = body.Day };
                    return limits;
                }
            })
            .On<SessionListRequestBody, SessionListBody>(UiMethods.SessionList, _ => SessionList);
    }

    private static UsageTotalBody Times(UsageTotalBody total, int times) => times == 1 ? total : total with
    {
        Requests = total.Requests * times,
        FreshInput = total.FreshInput * times,
        CacheRead = total.CacheRead * times,
        CacheWrite = total.CacheWrite * times,
        Output = total.Output * times,
        Reasoning = total.Reasoning * times,
        Costs = [.. total.Costs.Select(cost => new UsageCostBody(cost.Currency, (decimal.Parse(cost.Amount, CultureInfo.InvariantCulture) * times).ToString("0.00##########", CultureInfo.InvariantCulture), cost.Picos * times))],
        Unpriced = total.Unpriced * times,
        Free = total.Free * times,
    };
}
