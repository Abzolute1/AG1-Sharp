using System.Collections.ObjectModel;
using System.Globalization;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Domain.Ids;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// Models → Usage and cost: what the model requests of today, this week or this month used and cost, in total, by model and by session
/// (a session's own requests and each subagent's); and the owner's spend limits per session and per day, with today's spending against
/// the day limit. A known price is shown exactly, an unknown one as "No price" beside its tokens, never as a cost of nothing. While shown,
/// each <c>usage.changed</c> reads the figures again.
/// </summary>
public sealed partial class UsageViewModel : SettingsPageModel
{
    /// <summary>How many sessions show before "Show every session".</summary>
    public const int SessionsShown = 8;

    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private bool _reading;
    private bool _again;

    public UsageViewModel(ISettingsCalls calls, IUiDispatcher ui, TimeProvider? time = null)
        : base(calls, ui)
    {
        _time = time ?? TimeProvider.System;
    }

    /// <summary>The stretch of days counted.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PeriodWords), nameof(EmptyName))]
    public partial UsagePeriod Period { get; private set; } = UsagePeriod.Today;

    /// <summary>Everything counted in the period; null before the first read.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Cost), nameof(CostNote), nameof(Figures), nameof(Notes), nameof(Summary), nameof(PeriodWords))]
    public partial UsageTotalBody? Total { get; private set; }

    /// <summary>Whether "How this is counted" is open; closed at first, kept while the page lives.</summary>
    [ObservableProperty]
    public partial bool ShowsHow { get; set; }

    /// <summary>Whether every session shows, rather than the first <see cref="SessionsShown"/>.</summary>
    [ObservableProperty]
    public partial bool ShowsAllSessions { get; set; }

    /// <summary>Whether the page is on screen: only then does a <c>usage.changed</c> read the figures again.</summary>
    public bool IsShown { get; set; }

    /// <summary>How many sessions used something in the period.</summary>
    [ObservableProperty]
    public partial int SessionCount { get; private set; }

    /// <summary>Per model, the costliest first.</summary>
    public ObservableCollection<UsageLine> Models { get; } = [];

    /// <summary>Per session, newest activity first, each followed by its own requests and its subagents' when it has subagents.</summary>
    public ObservableCollection<UsageLine> Sessions { get; } = [];

    /// <summary>The spend limits.</summary>
    public SpendLimits Limits { get; } = new();

    /// <summary>The days counted, in words: "Today, 3 December", "Since Monday, 30 November", "Since 1 December".</summary>
    public string PeriodWords
    {
        get
        {
            (DateOnly since, DateOnly today) = Range(Period);
            return Period switch
            {
                UsagePeriod.Today => "Today, " + Day(today),
                UsagePeriod.Week => since == today ? "This week began today, Monday " + Day(today) : "Since Monday, " + Day(since),
                _ => "Since " + Day(since),
            };
        }
    }

    /// <summary>The whole period's cost: "$4.21", "at most $4.21", "No price", "Free".</summary>
    public string Cost => Total is { } total ? UsageFigures.Cost(total) : string.Empty;

    /// <summary>What the cost leaves out: "3 requests with no price"; empty when nothing.</summary>
    public string CostNote => Total is { } total ? UsageFigures.CostNote(total) : string.Empty;

    /// <summary>The period's figures, each a label and its exact count, in the order the page shows them.</summary>
    public IReadOnlyList<(string Label, string Value)> Figures => Total is not { } total ? [] :
    [
        ("Requests", UsageFigures.Count(total.Requests)),
        ("Fresh input", UsageFigures.Count(total.FreshInput)),
        ("Cache read", UsageFigures.Count(total.CacheRead)),
        ("Cache write", UsageFigures.Count(total.CacheWrite)),
        ("Output", UsageFigures.Count(total.Output)),
        ("Reasoning", UsageFigures.Count(total.Reasoning)),
    ];

    /// <summary>
    /// The one quiet line under the figures: what makes the cost other than a plain amount, short ("At most: the real cost is this or
    /// less · 17 requests ran on your own server, free"); empty when nothing does. The full sentences are under "How this is counted".
    /// </summary>
    public string Summary => Total is not { } total ? string.Empty : string.Join(
        " · ",
        new[]
        {
            total.AtMost ? "At most: the real cost is this or less" : string.Empty,
            total.Free > 0 ? UsageFigures.Count(total.Free) + (total.Free == 1 ? " request ran on your own server, free" : " requests ran on your own server, free") : string.Empty,
        }.Where(static part => part.Length > 0));

    /// <summary>What the figures mean where they are not plain amounts, one sentence each: the open "How this is counted".</summary>
    public IReadOnlyList<string> Notes
    {
        get
        {
            if (Total is not { } total)
            {
                return [];
            }

            var notes = new List<string>();
            if (total.AtMost)
            {
                notes.Add("\"At most\": some requests were priced at a provider's busier-hours rate, which it may not have charged. The real cost is this or less.");
            }

            if (total.Unpriced > 0)
            {
                notes.Add(UsageFigures.Count(total.Unpriced) + (total.Unpriced == 1 ? " request went to a model whose price is not known: its tokens are counted, its cost is not." : " requests went to models whose price is not known: their tokens are counted, their cost is not."));
            }

            if (total.Free > 0)
            {
                notes.Add(UsageFigures.Count(total.Free) + (total.Free == 1 ? " request went to a model on your own server, which costs nothing." : " requests went to models on your own server, which cost nothing."));
            }

            notes.Add("Reasoning is part of the output. Cache read is input the provider had kept from an earlier request, usually far cheaper than fresh input.");
            return notes;
        }
    }

    /// <summary>The name of the empty state: "No usage today", "No usage this week", "No usage this month".</summary>
    public string EmptyName => Period switch
    {
        UsagePeriod.Today => "No usage today",
        UsagePeriod.Week => "No usage this week",
        _ => "No usage this month",
    };

    /// <summary>Why a window that is not the owner's cannot change the limits; empty for the owner's.</summary>
    public string Refusal => CanChange ? string.Empty : "Only the owner's window can change spend limits. This window can see them but not change them.";

    /// <summary>The first and last day of <paramref name="period"/>, in this computer's calendar.</summary>
    public (DateOnly Since, DateOnly Today) Range(UsagePeriod period)
    {
        var today = DateOnly.FromDateTime(_time.GetLocalNow().DateTime);
        DateOnly since = period switch
        {
            UsagePeriod.Today => today,
            UsagePeriod.Week => today.AddDays(-(((int)today.DayOfWeek + 6) % 7)),
            _ => new DateOnly(today.Year, today.Month, 1),
        };
        return (since, today);
    }

    /// <summary>Counts <paramref name="period"/> instead and reads it.</summary>
    public Task ChooseAsync(UsagePeriod period, CancellationToken cancellationToken)
    {
        if (period == Period && Total is not null)
        {
            return Task.CompletedTask;
        }

        Period = period;
        ShowsAllSessions = false;
        return LoadAsync(cancellationToken);
    }

    /// <summary>
    /// Saves both limits as their fields hold them, when either changed; an empty field is no limit. A field that holds no amount is said
    /// plainly and nothing is sent.
    /// </summary>
    public async Task<bool> WriteLimitsAsync(CancellationToken cancellationToken)
    {
        if (!Limits.Edited)
        {
            return true;
        }

        if (!SpendLimits.TryRead(Limits.SessionText, out string? session) || !SpendLimits.TryRead(Limits.DayText, out string? day))
        {
            Note = "Write a limit as an amount in " + Limits.CurrencyWords + " above 0 with at most two decimals, such as 5 or 12.50, or leave it empty for no limit.";
            return false;
        }

        string sessionDraft = Limits.SessionText;
        string dayDraft = Limits.DayText;
        bool removed = (session is null && Limits.SessionSet.Length > 0) || (day is null && Limits.DaySet.Length > 0);
        UsageLimitsBody? answer = null;
        bool kept = await SaveAsync(
            async () => answer = await Calls.CallAsync<UsageLimitSetBody, UsageLimitsBody>(UiMethods.UsageLimitSet, new UsageLimitSetBody(session, day), cancellationToken).ConfigureAwait(false),
            removed ? "Saved. That limit is removed." : "Saved").ConfigureAwait(false);
        Ui.Post(() =>
        {
            if ((answer ?? Limits.Body) is { } current)
            {
                string? nextSession = string.Equals(sessionDraft, Limits.SessionText, StringComparison.Ordinal) ? null : Limits.SessionText;
                string? nextDay = string.Equals(dayDraft, Limits.DayText, StringComparison.Ordinal) ? null : Limits.DayText;
                Limits.Take(current);
                Limits.SessionText = nextSession ?? Limits.SessionText;
                Limits.DayText = nextDay ?? Limits.DayText;
            }
        });
        return kept;
    }

    /// <inheritdoc />
    public override void OnEvent(Envelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.Kind != EnvelopeKind.Event || !string.Equals(envelope.Method, UiMethods.UsageChanged, StringComparison.Ordinal) || !IsShown || IsLoading)
        {
            return;
        }

        // One read at a time: changes that come while one is on its way make one more read after it, not one each.
        lock (_gate)
        {
            if (_reading)
            {
                _again = true;
                return;
            }

            _reading = true;
        }

        _ = Task.Run(FollowAsync);
    }

    /// <inheritdoc />
    protected override async Task<bool> ReadAsync(CancellationToken cancellationToken)
    {
        (DateOnly since, DateOnly today) = Range(Period);
        var request = new UsageReadBody(Since: Iso(since), Until: Iso(today));
        UsageBody usage = await Calls.CallAsync<UsageReadBody, UsageBody>(UiMethods.UsageRead, request, cancellationToken).ConfigureAwait(false);
        IReadOnlyDictionary<SessionId, string> titles = await TitlesAsync(cancellationToken).ConfigureAwait(false);
        Ui.Post(() => Show(usage, titles));
        return usage.Total.Requests == 0;
    }

    private async Task FollowAsync()
    {
        while (true)
        {
            await LoadAsync(CancellationToken.None).ConfigureAwait(false);
            lock (_gate)
            {
                if (!_again)
                {
                    _reading = false;
                    return;
                }

                _again = false;
            }
        }
    }

    /// <summary>The sessions' titles, as the session list gives them; none when it cannot be read, so the figures still show.</summary>
    private async Task<IReadOnlyDictionary<SessionId, string>> TitlesAsync(CancellationToken cancellationToken)
    {
        try
        {
            SessionListBody sessions = await Calls.CallAsync<SessionListRequestBody, SessionListBody>(UiMethods.SessionList, new SessionListRequestBody(IncludeArchived: true), cancellationToken).ConfigureAwait(false);
            return sessions.Sessions.Where(static session => session.Title is { Length: > 0 }).ToDictionary(static session => session.SessionId, static session => session.Title!);
        }
        catch (HostCallException)
        {
            return new Dictionary<SessionId, string>();
        }
    }

    private void Show(UsageBody usage, IReadOnlyDictionary<SessionId, string> titles)
    {
        Total = usage.Total;
        Limits.Refresh(usage.Limits);
        Models.Clear();
        foreach (UsageModelBody model in usage.Models)
        {
            // The Host's names for a person (2026-12-03); the ids as they are from an older Host. The model's id is the row's tooltip.
            string name = model.ModelName is { Length: > 0 } named ? named : model.Model;
            string provider = model.ProviderName is { Length: > 0 } maker ? maker : model.Provider;
            Models.Add(new UsageLine(name, provider, model.Total, "usage.model." + model.Provider + "." + model.Model, Id: model.Model));
        }

        Sessions.Clear();
        SessionCount = usage.Sessions.Count;
        foreach (UsageSessionBody session in usage.Sessions)
        {
            string name = titles.TryGetValue(session.SessionId, out string? title) ? title : "Untitled session";
            string id = "usage.session." + session.SessionId.ToString();
            int subagents = session.Subagents.Count;
            Sessions.Add(new UsageLine(name, subagents == 0 ? string.Empty : subagents == 1 ? "With 1 subagent" : "With " + subagents.ToString(CultureInfo.InvariantCulture) + " subagents", session.Total, id));
            if (subagents == 0)
            {
                continue;
            }

            Sessions.Add(new UsageLine("Its own requests", string.Empty, session.Own, id + ".own", IsPart: true));
            for (int index = 0; index < subagents; index++)
            {
                UsageSubagentBody subagent = session.Subagents[index];
                string label = titles.TryGetValue(subagent.SessionId, out string? named) ? "Subagent: " + named : "Subagent " + (index + 1).ToString(CultureInfo.InvariantCulture);
                Sessions.Add(new UsageLine(label, string.Empty, subagent.Total, "usage.subagent." + subagent.SessionId.ToString(), IsPart: true));
            }
        }
    }

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Day(DateOnly day) => day.ToString("d MMMM", CultureInfo.InvariantCulture);
}
