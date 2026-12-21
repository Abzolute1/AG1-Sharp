using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Desktop.Tests.Pages;

/// <summary>
/// Models → Usage and cost against a scripted Host: the days each choice counts, the figures exact and short, known prices as
/// amounts and never "$0.00" for an unknown one, "at most" where the Host says so, free usage as free, sessions with their own requests
/// and their subagents', spend limits sent as decimal strings with an empty field for no limit, and the figures read again on
/// <c>usage.changed</c> while shown.
/// </summary>
public sealed class UsageTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static (UsageViewModel Page, SampleSettingsCalls Host) Make(bool owner = true)
    {
        var host = new SampleSettingsCalls(owner);
        UsageSamples.Install(host);
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 3, 21, 30, 0, TimeSpan.Zero));
        time.SetLocalTimeZone(TimeZoneInfo.Utc);
        return (new UsageViewModel(host, new InlineUi(), time), host);
    }

    [Fact]
    public async Task Today_this_week_and_this_month_ask_for_their_days_and_say_them()
    {
        (UsageViewModel page, SampleSettingsCalls host) = Make();

        await page.LoadAsync(Ct);
        Assert.Equal(new UsageReadBody(Since: "2026-12-03", Until: "2026-12-03"), host.Sent.First(static sent => string.Equals(sent.Method, UiMethods.UsageRead, StringComparison.Ordinal)).Body);
        Assert.Equal("Today, 3 December", page.PeriodWords);

        await page.ChooseAsync(UsagePeriod.Week, Ct);
        Assert.Equal(new UsageReadBody(Since: "2026-11-30", Until: "2026-12-03"), host.Sent.Last(static sent => string.Equals(sent.Method, UiMethods.UsageRead, StringComparison.Ordinal)).Body);
        Assert.Equal("Since Monday, 30 November", page.PeriodWords);

        await page.ChooseAsync(UsagePeriod.Month, Ct);
        Assert.Equal(new UsageReadBody(Since: "2026-12-01", Until: "2026-12-03"), host.Sent.Last(static sent => string.Equals(sent.Method, UiMethods.UsageRead, StringComparison.Ordinal)).Body);
        Assert.Equal("Since 1 December", page.PeriodWords);
        Assert.Equal("at most $38.77", page.Cost);
    }

    [Theory]
    [InlineData(0, "2026-12-28", "2026-12-28", "This week began today, Monday 28 December", "at most $7.75")]
    [InlineData(1, "2026-12-28", "2026-12-29", "Since Monday, 28 December", "at most $38.77")]
    [InlineData(2, "2026-12-28", "2026-12-30", "Since Monday, 28 December", "at most $38.77")]
    [InlineData(3, "2026-12-28", "2026-12-31", "Since Monday, 28 December", "at most $38.77")]
    [InlineData(4, "2026-12-28", "2027-01-01", "Since Monday, 28 December", "at most $38.77")]
    [InlineData(5, "2026-12-28", "2027-01-02", "Since Monday, 28 December", "at most $38.77")]
    [InlineData(6, "2026-12-28", "2027-01-03", "Since Monday, 28 December", "at most $38.77")]
    [InlineData(7, "2027-01-04", "2027-01-04", "This week began today, Monday 4 January", "at most $7.75")]
    public async Task Weekly_usage_follows_the_local_Monday_across_new_year(int day, string since, string until, string caption, string cost)
    {
        // Local Monday at 00:30 is still Sunday in UTC.
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 27, 22, 30, 0, TimeSpan.Zero).AddDays(day));
        time.SetLocalTimeZone(TimeZoneInfo.CreateCustomTimeZone("UTC+02", TimeSpan.FromHours(2), "UTC+02", "UTC+02"));
        var host = new SampleSettingsCalls(true);
        UsageSamples.Install(host);
        var page = new UsageViewModel(host, new InlineUi(), time);

        await page.LoadAsync(Ct);
        await page.ChooseAsync(UsagePeriod.Week, Ct);

        Assert.Equal(UsagePeriod.Week, page.Period);
        Assert.Equal(new UsageReadBody(Since: since, Until: until), host.Sent.Last(static sent => string.Equals(sent.Method, UiMethods.UsageRead, StringComparison.Ordinal)).Body);
        Assert.Equal(caption, page.PeriodWords);
        Assert.Equal(cost, page.Cost);
    }

    [Fact]
    public async Task The_total_shows_exact_figures_and_its_cost_with_at_most_and_what_had_no_price()
    {
        (UsageViewModel page, _) = Make();
        await page.LoadAsync(Ct);

        Assert.True(page.IsReady);
        Assert.Equal(("at most $7.75", "3 requests with no price"), (page.Cost, page.CostNote));
        Assert.Equal(
            [("Requests", "71"), ("Fresh input", "338,940"), ("Cache read", "3,622,800"), ("Cache write", "241,600"), ("Output", "163,620"), ("Reasoning", "57,300")],
            page.Figures);
        Assert.Contains(page.Notes, static note => note.StartsWith("\"At most\"", StringComparison.Ordinal));
        Assert.Contains("3 requests went to models whose price is not known: their tokens are counted, their cost is not.", page.Notes, StringComparer.Ordinal);
        Assert.Contains("17 requests went to models on your own server, which cost nothing.", page.Notes, StringComparer.Ordinal);
    }

    [Fact]
    public async Task By_model_each_model_shows_the_Hosts_names_for_it_and_its_provider_with_its_id_as_the_tooltip_and_one_quiet_line()
    {
        (UsageViewModel page, SampleSettingsCalls host) = Make();
        await page.LoadAsync(Ct);

        // The Host's names (2026-12-03), not the desktop's own: no model.list is read to name them.
        Assert.Equal(["Opus 5.5", "GPT-5.5", "Qwen3.6-35B-A3B", "moonshot-kimi-k3"], page.Models.Select(static line => line.Name), StringComparer.Ordinal);
        Assert.Equal(["Anthropic", "OpenAI", "This PC", "OpenRouter"], page.Models.Select(static line => line.Detail), StringComparer.Ordinal);
        Assert.DoesNotContain(host.Sent, static sent => string.Equals(sent.Method, UiMethods.ModelList, StringComparison.Ordinal));
        Assert.Equal("claude-opus-5-5", page.Models[0].Tip);
        Assert.Equal("At most: the real cost is this or less · 17 requests ran on your own server, free", page.Summary);
        Assert.False(page.ShowsHow);
        Assert.Equal(4, page.Notes.Count);
    }

    [Fact]
    public async Task By_model_a_known_price_is_its_amount_an_unknown_one_is_No_price_and_never_nothing_and_a_free_one_is_Free()
    {
        (UsageViewModel page, _) = Make();
        await page.LoadAsync(Ct);

        Assert.Equal(["claude-opus-5-5", "gpt-5.5", "Qwen3.6-35B-A3B", "moonshot-kimi-k3"], page.Models.Select(static line => line.Tip), StringComparer.Ordinal);
        Assert.Equal(["$6.84", "at most $0.91", "Free", "No price"], page.Models.Select(static line => line.Cost), StringComparer.Ordinal);
        UsageLine opus = page.Models[0];
        Assert.Equal(("42", "182k", "3.41M", "241k", "96.4k", "31.2k"), (opus.Requests, opus.FreshInput, opus.CacheRead, opus.CacheWrite, opus.Output, opus.Reasoning));
        Assert.Contains("3,412,800 read from the cache", opus.AccessibleName, StringComparison.Ordinal);
        Assert.Contains("exactly $6.842145", opus.AccessibleName, StringComparison.Ordinal);
        UsageLine unpriced = page.Models[3];
        Assert.Equal(("12.4k", "3,100"), (unpriced.FreshInput, unpriced.Output));
        Assert.Contains("no price known", unpriced.AccessibleName, StringComparison.Ordinal);
        Assert.DoesNotContain(page.Models, static line => line.Cost.Contains("$0.00", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("0.004213", 0, 0, false, "$0.0042")]
    [InlineData("0.00004", 0, 0, false, "under $0.0001")]
    [InlineData("12.345678", 0, 0, true, "at most $12.35")]
    [InlineData("1234.5", 2, 0, false, "$1,234.50")]
    [InlineData(null, 4, 0, false, "No price")]
    [InlineData(null, 0, 5, false, "Free")]
    [InlineData(null, 2, 3, false, "No price")]
    public void A_cost_is_never_a_zero_amount_for_an_unknown_price(string? amount, long unpriced, long free, bool atMost, string shown)
    {
        UsageTotalBody total = UsageSamples.Total(5, 100, 0, 0, 50, 0, amount, unpriced, free, atMost);

        Assert.Equal(shown, UsageFigures.Cost(total));
        Assert.NotEqual("$0.00", UsageFigures.Cost(total), StringComparer.Ordinal);
        Assert.Equal(amount is not null && unpriced > 0 ? "2 requests with no price" : string.Empty, UsageFigures.CostNote(total));
    }

    [Fact]
    public async Task A_session_with_subagents_shows_its_own_requests_and_each_subagents_named_where_the_list_names_them()
    {
        (UsageViewModel page, _) = Make();
        await page.LoadAsync(Ct);

        Assert.Equal(3, page.SessionCount);
        Assert.Equal(
            [("Fix the sign-in page and its tests", "With 2 subagents", false, "$5.12"), ("Its own requests", string.Empty, true, "$3.01"), ("Subagent: Write the missing tests", string.Empty, true, "$1.40"), ("Subagent 2", string.Empty, true, "$0.71"), ("Plan the December release", string.Empty, false, "at most $2.63"), ("Summarise the meeting notes", string.Empty, false, "No price")],
            page.Sessions.Select(static line => (line.Name, line.Detail, line.IsPart, line.Cost)));
        Assert.Equal("usage.session." + UsageSamples.SignIn.ToString(), page.Sessions[0].AutomationId);
    }

    [Fact]
    public async Task A_session_list_that_cannot_be_read_leaves_the_figures_with_plain_names()
    {
        (UsageViewModel page, SampleSettingsCalls host) = Make();
        _ = host.Refuse(UiMethods.SessionList, "No");

        await page.LoadAsync(Ct);

        Assert.True(page.IsReady);
        Assert.Equal("Untitled session", page.Sessions[0].Name);
        Assert.Equal("Subagent 1", page.Sessions[2].Name);
    }

    [Fact]
    public async Task No_usage_is_the_empty_state_with_its_period_and_the_limits_still_show_and_a_refused_read_says_why()
    {
        (UsageViewModel page, SampleSettingsCalls host) = Make();
        UsageTotalBody none = UsageSamples.Total(0, 0, 0, 0, 0, 0, null);
        _ = host.On<UsageReadBody, UsageBody>(UiMethods.UsageRead, body => new UsageBody(body.Since!, body.Until!, none, [], [], [], UsageSamples.Limits with { SpentToday = UsageSamples.Cost("0.00"), UnpricedToday = 0 }));

        await page.ChooseAsync(UsagePeriod.Week, Ct);

        Assert.True(page.IsEmpty);
        Assert.Equal("No usage this week", page.EmptyName);
        Assert.Equal(("10.00", "25.00"), (page.Limits.SessionText, page.Limits.DayText));
        Assert.Equal("Nothing spent yet today of the $25.00 day limit.", page.Limits.Today);

        _ = host.Refuse(UiMethods.UsageRead, "The usage could not be read");
        await page.LoadAsync(Ct);
        Assert.True(page.IsFailed);
        Assert.Equal("The usage could not be read.", page.Problem);
    }

    [Fact]
    public async Task Todays_spending_is_said_against_the_day_limit_with_what_has_no_price()
    {
        (UsageViewModel page, _) = Make();
        await page.LoadAsync(Ct);

        Assert.Equal(("$10.00", "$25.00", "US dollars"), (page.Limits.SessionSet, page.Limits.DaySet, page.Limits.CurrencyWords));
        Assert.Equal("Today so far: $7.75 of the $25.00 day limit, 31%. 3 requests today have no known price, so they are not counted against the limits.", page.Limits.Today);
    }

    [Fact]
    public async Task A_totals_refresh_preserves_the_draft_until_it_is_saved()
    {
        (UsageViewModel page, SampleSettingsCalls host) = Make();
        await page.LoadAsync(Ct);
        page.Limits.DayText = "2,50";
        await page.LoadAsync(Ct);
        Assert.Equal("2,50", page.Limits.DayText);
        Assert.True(await page.WriteLimitsAsync(Ct));
        Assert.Equal(new UsageLimitSetBody("10.00", "2.50"), host.Sent[^1].Body);
    }

    [Fact]
    public async Task Limits_are_sent_together_as_decimal_strings_an_empty_field_removes_one_and_a_wrong_one_is_not_sent()
    {
        (UsageViewModel page, SampleSettingsCalls host) = Make();
        await page.LoadAsync(Ct);

        Assert.True(await page.WriteLimitsAsync(Ct));
        Assert.DoesNotContain(host.Sent, static sent => string.Equals(sent.Method, UiMethods.UsageLimitSet, StringComparison.Ordinal));

        page.Limits.SessionText = "$12,5";
        Assert.True(await page.WriteLimitsAsync(Ct));
        Assert.Equal(new UsageLimitSetBody(Session: "12.50", Day: "25.00"), host.Sent[^1].Body);
        Assert.Equal(("Saved", "12.50"), (page.Note, page.Limits.SessionText));

        page.Limits.DayText = " ";
        Assert.True(await page.WriteLimitsAsync(Ct));
        Assert.Equal(new UsageLimitSetBody(Session: "12.50", Day: null), host.Sent[^1].Body);
        Assert.Equal("Saved. That limit is removed.", page.Note);
        Assert.Equal(string.Empty, page.Limits.DaySet);

        int sent = host.Sent.Count;
        page.Limits.SessionText = "1.234";
        Assert.False(await page.WriteLimitsAsync(Ct));
        Assert.Equal(sent, host.Sent.Count);
        Assert.StartsWith("Write a limit as an amount in US dollars above 0 with at most two decimals", page.Note, StringComparison.Ordinal);

        _ = host.Refuse(UiMethods.UsageLimitSet, "The limits could not be saved");
        page.Limits.SessionText = "3";
        Assert.False(await page.WriteLimitsAsync(Ct));
        Assert.Equal(new UsageLimitSetBody(Session: "3.00", Day: null), host.Sent[^1].Body);
        Assert.Equal(("The limits could not be saved.", "12.50"), (page.Note, page.Limits.SessionText));
    }

    [Theory]
    [InlineData("5", "5.00")]
    [InlineData("2,50", "2.50")]
    [InlineData("1,000", "1000.00")]
    [InlineData("$ 7.5", "7.50")]
    public void A_limit_is_read_as_a_decimal_string(string typed, string sent)
    {
        Assert.True(SpendLimits.TryRead(typed, out string? limit));
        Assert.Equal(sent, limit);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-3")]
    [InlineData("ten")]
    [InlineData("0.001")]
    [InlineData("0,005")]
    [InlineData("1,2,3")]
    [InlineData("€")]
    [InlineData("£25")]
    [InlineData("$")]
    [InlineData("1.234,56")]
    [InlineData("1.000")]
    public void A_limit_that_is_no_amount_above_zero_with_two_decimals_is_refused(string typed) =>
        Assert.False(SpendLimits.TryRead(typed, out _));

    [Fact]
    public async Task A_window_that_is_not_the_owners_sees_the_limits_and_is_told_why_it_cannot_change_them()
    {
        (UsageViewModel page, _) = Make(owner: false);
        await page.LoadAsync(Ct);

        Assert.False(page.CanChange);
        Assert.Equal("Only the owner's window can change spend limits. This window can see them but not change them.", page.Refusal);
    }

    [Fact]
    public async Task Usage_changed_reads_the_figures_again_only_while_the_page_is_shown()
    {
        (UsageViewModel page, SampleSettingsCalls host) = Make();
        await page.LoadAsync(Ct);
        int reads = host.Sent.Count(static sent => string.Equals(sent.Method, UiMethods.UsageRead, StringComparison.Ordinal));
        var changed = new Envelope(EnvelopeKind.Event, 0, UiMethods.UsageChanged, IpcBody.Encode(new UsageChangedBody(UsageSamples.SignIn, TurnId.FromValue(7), "anthropic", "claude-opus-5-5", UsageSamples.Total(1, 10, 0, 0, 5, 0, "0.01"))));

        page.OnEvent(changed);
        Assert.Equal(reads, host.Sent.Count(static sent => string.Equals(sent.Method, UiMethods.UsageRead, StringComparison.Ordinal)));

        UsageTotalBody more = UsageSamples.Day with { Requests = 72 };
        _ = host.On<UsageReadBody, UsageBody>(UiMethods.UsageRead, body => new UsageBody(body.Since!, body.Until!, more, [], [], [], UsageSamples.Limits));
        page.IsShown = true;
        page.OnEvent(changed);

        await InlineUi.UntilAsync(page, () => page.Total?.Requests == 72, Ct);
        Assert.Equal(("Requests", "72"), page.Figures[0]);
    }

    [Fact]
    public async Task An_older_Host_that_names_nothing_has_its_ids_shown_as_they_are()
    {
        (UsageViewModel page, SampleSettingsCalls host) = Make();
        _ = host.On<UsageReadBody, UsageBody>(UiMethods.UsageRead, body => new UsageBody(
            body.Since!, body.Until!, UsageSamples.Day, [], [], [.. UsageSamples.Models.Select(static model => model with { ModelName = null, ProviderName = null })], UsageSamples.Limits));

        await page.LoadAsync(Ct);

        Assert.Equal(["claude-opus-5-5", "gpt-5.5", "Qwen3.6-35B-A3B", "moonshot-kimi-k3"], page.Models.Select(static line => line.Name), StringComparer.Ordinal);
        Assert.Equal(["anthropic", "openai", "local", "openrouter"], page.Models.Select(static line => line.Detail), StringComparer.Ordinal);
    }
}
