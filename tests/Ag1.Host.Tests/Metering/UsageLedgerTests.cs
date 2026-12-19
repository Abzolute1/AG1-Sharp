using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Host.Metering;
using Ag1.Journal.Rows;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Host.Tests.Metering;

/// <summary>
/// The Host's cost meter (2026-12-03): <c>usage.read</c> puts the journal's sums together per session (its subagents within it), day and
/// model, exactly, with requests of no known price counted apart and never at a cost of nothing; the spend limits hold a request back
/// once a session, with its subagents, or the day has spent them, saying which limit, how much and how to raise it; and a limit is an
/// amount above 0 with at most two decimals. None is set by default.
/// </summary>
public sealed class UsageLedgerTests : IDisposable
{
    private static readonly SessionId Root = new(1), Child = new(2), Other = new(3);
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 15, 0, 0, TimeSpan.Zero);
    private readonly DirectoryInfo _data = Directory.CreateTempSubdirectory("ag1s-usage-");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _data.Delete(recursive: true);

    [Theory]
    [InlineData("{")]
    [InlineData("""{"version":999,"currency":"USD"}""")]
    [InlineData("""{"version":1,"currency":"USD","dayPicos":-1}""")]
    public async Task A_bad_policy_blocks_requests_until_it_is_repaired(string json)
    {
        await File.WriteAllTextAsync(Path.Combine(_data.FullName, "usage-limits.json"), json, Ct);
        UsageLedger ledger = Ledger();
        Assert.Contains("Paid requests are paused", await ledger.RefusalAsync(Root, Ct), StringComparison.Ordinal);
        await Assert.ThrowsAsync<Ag1Exception>(() => ledger.LimitsAsync(Ct));
        await ledger.SetLimitsAsync(new UsageLimitSetBody("1", "2"), Ct);
        Assert.Null(await ledger.RefusalAsync(Root, Ct));
        Assert.Equal("2.00", (await ledger.LimitsAsync(Ct)).Day);
    }

    [Fact]
    public async Task Siblings_share_session_room_and_recheck_the_journal_when_a_call_finishes()
    {
        const long dollar = UsageMoney.PicosPerUnit;
        var rows = new List<UsageDayRow>();
        var reader = new Rows(rows, new Dictionary<SessionId, SessionId?> { [Root] = null, [Child] = Root, [Other] = null });
        var ledger = new UsageLedger(reader, new UsageLimitStore(_data.FullName), Clock());
        Assert.Null(await ledger.AdmitAsync(Root, dollar, null, Ct));
        await ledger.SetLimitsAsync(new UsageLimitSetBody(Session: "2"), Ct);

        using IDisposable? first = await ledger.AdmitAsync(Root, dollar, null, Ct);
        using IDisposable? second = await ledger.AdmitAsync(Child, dollar, null, Ct);
        Assert.NotNull(first);
        Assert.NotNull(second);
        Task<IDisposable?> waiting = ledger.AdmitAsync(Child, 1, null, Ct).AsTask();
        Assert.False(waiting.IsCompleted);
        using IDisposable? unrelated = await ledger.AdmitAsync(Other, 2 * dollar, null, Ct);
        Assert.NotNull(unrelated);
        Assert.Null(await ledger.AdmitAsync(Root, 0, null, Ct));

        rows.Add(Row("2026-12-03", Root, Root, "p", "m", 2 * dollar));
        first.Dispose();
        Ag1Exception refused = await Assert.ThrowsAsync<Ag1Exception>(() => waiting.WaitAsync(TimeSpan.FromSeconds(5), Ct));
        Assert.Equal(ErrorCodes.SpendLimitReached, refused.Code);
        Assert.Contains("per session", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_shared_daily_limit_wakes_on_a_change_and_a_cancelled_waiter_holds_nothing()
    {
        const long dollar = UsageMoney.PicosPerUnit;
        UsageLedger ledger = Ledger();
        await ledger.SetLimitsAsync(new UsageLimitSetBody(Day: "1"), Ct);
        using IDisposable? only = await ledger.AdmitAsync(Root, 2 * dollar, null, Ct);
        Assert.NotNull(only);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        Task<IDisposable?> cancelled = ledger.AdmitAsync(Other, dollar, null, stop.Token).AsTask();
        Assert.False(cancelled.IsCompleted);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);

        Task<IDisposable?> waiting = ledger.AdmitAsync(Other, dollar, null, Ct).AsTask();
        Assert.False(waiting.IsCompleted);
        await ledger.SetLimitsAsync(new UsageLimitSetBody(Day: "3"), Ct);
        using IDisposable? admitted = await waiting.WaitAsync(TimeSpan.FromSeconds(5), Ct);
        Assert.NotNull(admitted);
        Task<IDisposable?> last = ledger.AdmitAsync(Child, dollar, null, Ct).AsTask();
        Assert.False(last.IsCompleted);
        await ledger.SetLimitsAsync(new UsageLimitSetBody(), Ct);
        Assert.Null(await last.WaitAsync(TimeSpan.FromSeconds(5), Ct));
    }

    [Fact]
    public async Task An_in_flight_call_across_midnight_is_checked_against_the_day_it_finishes()
    {
        const long dollar = UsageMoney.PicosPerUnit;
        var rows = new List<UsageDayRow> { Row("2026-12-03", Root, Root, "p", "m", dollar) };
        FakeTimeProvider clock = Clock();
        var ledger = new UsageLedger(new Rows(rows, new Dictionary<SessionId, SessionId?>()), new UsageLimitStore(_data.FullName), clock);
        await ledger.SetLimitsAsync(new UsageLimitSetBody(Day: "2"), Ct);
        using IDisposable? first = await ledger.AdmitAsync(Root, dollar, null, Ct);
        Assert.NotNull(first);
        Task<IDisposable?> waiting = ledger.AdmitAsync(Other, dollar, null, Ct).AsTask();
        Assert.False(waiting.IsCompleted);

        clock.Advance(TimeSpan.FromDays(1));
        rows.Add(Row("2026-12-04", Root, Root, "p", "m", dollar));
        first.Dispose();
        using IDisposable? next = await waiting.WaitAsync(TimeSpan.FromSeconds(5), Ct);
        Assert.NotNull(next);
        Assert.Equal("1.00", (await ledger.LimitsAsync(Ct)).SpentToday.Amount);
    }

    [Fact]
    public async Task A_release_during_a_balance_read_invalidates_the_stale_result()
    {
        var pool = new SpendReservations();
        using IDisposable? first = await pool.EnterAsync(1, _ => ValueTask.FromResult(new RemainingSpend(Day: 1)), null, Ct);
        Assert.NotNull(first);
        int reads = 0;
        ValueTask<RemainingSpend> Read(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (++reads == 1)
            {
                first.Dispose();
                return ValueTask.FromResult(new RemainingSpend(Day: 1));
            }

            return ValueTask.FromResult(new RemainingSpend(Refusal: "Limit reached."));
        }

        Ag1Exception refused = await Assert.ThrowsAsync<Ag1Exception>(() => pool.EnterAsync(1, Read, null, Ct).AsTask());
        Assert.Equal(ErrorCodes.SpendLimitReached, refused.Code);
        Assert.Equal(2, reads);
    }

    [Fact]
    public async Task With_no_limit_set_nothing_is_held_back()
    {
        UsageLedger ledger = Ledger(Row("2026-12-03", Root, Root, "anthropic", "claude-opus-5-5", cost: 50 * UsageMoney.PicosPerUnit));

        Assert.Null(await ledger.RefusalAsync(Root, Ct));
        UsageLimitsBody limits = await ledger.LimitsAsync(Ct);
        Assert.Equal(("USD", (string?)null, (string?)null, "50.00"), (limits.Currency, limits.Session, limits.Day, limits.SpentToday.Amount));
    }

    [Fact]
    public async Task A_session_that_has_spent_its_limit_with_its_subagents_is_held_back_with_the_words_that_say_how_to_go_on()
    {
        UsageLedger ledger = Ledger(
            Row("2026-12-02", Root, Root, "anthropic", "claude-opus-5-5", cost: 3 * UsageMoney.PicosPerUnit),
            Row("2026-12-03", Child, Root, "anthropic", "claude-haiku-5-5", cost: 2 * UsageMoney.PicosPerUnit),
            Row("2026-12-03", Other, Other, "openai", "gpt-6.2-sol", cost: UsageMoney.PicosPerUnit));
        await ledger.SetLimitsAsync(new UsageLimitSetBody(Session: "5"), Ct);

        string? refusal = await ledger.RefusalAsync(Child, Ct);

        Assert.NotNull(refusal);
        Assert.Contains("This session has spent $5.00, which reaches its spend limit of $5.00 per session", refusal, StringComparison.Ordinal);
        Assert.Contains("ag1s usage limit --session", refusal, StringComparison.Ordinal);
        Assert.Equal(refusal, await ledger.RefusalAsync(Root, Ct));
        Assert.Null(await ledger.RefusalAsync(Other, Ct));
    }

    [Fact]
    public async Task The_day_s_limit_counts_today_s_priced_requests_of_every_session_and_nothing_else()
    {
        UsageLedger ledger = Ledger(
            Row("2026-12-02", Root, Root, "anthropic", "claude-opus-5-5", cost: 9 * UsageMoney.PicosPerUnit),
            Row("2026-12-03", Root, Root, "anthropic", "claude-opus-5-5", cost: 1 * UsageMoney.PicosPerUnit),
            Row("2026-12-03", Other, Other, "yours", "some-model", cost: 0, priced: 0));
        await ledger.SetLimitsAsync(new UsageLimitSetBody(Day: "1.50"), Ct);

        Assert.Null(await ledger.RefusalAsync(Other, Ct));
        UsageLimitsBody limits = await ledger.LimitsAsync(Ct);
        Assert.Equal(("1.50", "1.00", 1L), (limits.Day, limits.SpentToday.Amount, limits.UnpricedToday));

        await ledger.SetLimitsAsync(new UsageLimitSetBody(Day: "1"), Ct);
        Assert.Contains("Today's requests have cost $1.00, which reaches the daily spend limit of $1.00", await ledger.RefusalAsync(Other, Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Usage_is_read_per_session_with_its_subagents_per_day_and_per_model_exactly_and_unpriced_requests_apart()
    {
        UsageLedger ledger = Ledger(
            Row("2026-12-02", Root, Root, "anthropic", "claude-opus-5-5", cost: 7_050_000_000),
            Row("2026-12-03", Child, Root, "anthropic", "claude-haiku-5-5", cost: 3),
            Row("2026-12-03", Other, Other, "yours", "some-model", cost: 0, priced: 0),
            Row("2026-12-03", Other, Other, "deepseek", "deepseek-flash", cost: 1_000_000, atMost: 1));

        UsageBody all = await ledger.ReadAsync(new UsageReadBody(), Ct);

        Assert.Equal(("2026-12-02", "2026-12-03", 4L, 1L, true), (all.Since, all.Until, all.Total.Requests, all.Total.Unpriced, all.Total.AtMost));
        UsageCostBody total = Assert.Single(all.Total.Costs);
        Assert.Equal(("USD", "0.007051000003", 7_051_000_003L), (total.Currency, total.Amount, total.Picos));
        UsageSessionBody root = all.Sessions.Single(static session => session.SessionId == Root);
        Assert.Equal(("0.007050000003", "0.00705"), (root.Total.Costs[0].Amount, root.Own.Costs[0].Amount));
        Assert.Equal(Child, Assert.Single(root.Subagents).SessionId);
        Assert.Equal(["2026-12-02", "2026-12-03"], all.Days.Select(static day => day.Day), StringComparer.Ordinal);
        Assert.Equal("claude-opus-5-5", all.Models[0].Model);
        UsageModelBody unpriced = all.Models.Single(static model => string.Equals(model.Model, "some-model", StringComparison.Ordinal));
        Assert.Equal((0, 1L), (unpriced.Total.Costs.Count, unpriced.Total.Unpriced));

        UsageBody child = await ledger.ReadAsync(new UsageReadBody(Child), Ct);
        Assert.Equal((1L, "0.000000000003"), (child.Total.Requests, child.Total.Costs[0].Amount));

        UsageBody day = await ledger.ReadAsync(new UsageReadBody(Since: "2026-12-03", Until: "2026-12-03"), Ct);
        Assert.Equal(3L, day.Total.Requests);
    }

    [Fact]
    public async Task Each_model_s_figures_carry_the_model_s_and_the_provider_s_names_from_the_catalog_else_their_ids()
    {
        UsageLedger ledger = Ledger(
            Row("2026-12-03", Root, Root, "anthropic", "claude-opus-5-5", cost: 2),
            Row("2026-12-03", Root, Root, "anthropic", "claude-unlisted", cost: 1),
            Row("2026-12-03", Other, Other, "local", "qwen3.6-35b-a3b", cost: 0, priced: 0),
            Row("2026-12-03", Other, Other, "yours", "some-model", cost: 0, priced: 0));

        UsageBody all = await ledger.ReadAsync(new UsageReadBody(), Ct);

        (string?, string?) Names(string model) => all.Models.Single(one => string.Equals(one.Model, model, StringComparison.Ordinal)) is { } found ? (found.ProviderName, found.ModelName) : default;
        Assert.Equal(("Anthropic", "Claude Opus 5.5"), Names("claude-opus-5-5"));
        Assert.Equal(("Anthropic", "claude-unlisted"), Names("claude-unlisted"));
        Assert.Equal(("This PC", "qwen3.6-35b-a3b"), Names("qwen3.6-35b-a3b"));
        Assert.Equal(("yours", "some-model"), Names("some-model"));
    }

    [Fact]
    public void One_request_s_usage_event_carries_the_names_a_person_reads_beside_the_ids()
    {
        var usage = new Ag1.Contracts.Events.ModelUsageRecorded(new TurnId(4), 1, "deepseek", "deepseek-flash", "2026-12-03", 10, 0, 0, 0, 5, 0);

        UsageChangedBody changed = UsageReport.Changed(Root, usage, names: null);

        Assert.Equal((Root, "deepseek", "deepseek-flash", "DeepSeek", "DeepSeek Flash"), (changed.SessionId, changed.Provider, changed.Model, changed.ProviderName, changed.ModelName));
        Assert.Equal(15L, changed.Request.FreshInput + changed.Request.Output);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("1.234")]
    [InlineData("five")]
    [InlineData("2000000")]
    public async Task A_limit_that_is_not_an_amount_above_0_with_at_most_two_decimals_is_refused_and_the_limits_stay(string amount)
    {
        UsageLedger ledger = Ledger();
        await ledger.SetLimitsAsync(new UsageLimitSetBody(Session: "3"), Ct);

        await Assert.ThrowsAsync<MalformedValueException>(() => ledger.SetLimitsAsync(new UsageLimitSetBody(Session: amount), Ct));

        Assert.Equal("3.00", (await ledger.LimitsAsync(Ct)).Session);
        Assert.Equal("3.00", (await new UsageLedger(new Rows([], new Dictionary<SessionId, SessionId?>()), new UsageLimitStore(_data.FullName), Clock()).LimitsAsync(Ct)).Session);
    }

    [Fact]
    public async Task A_day_that_is_not_a_date_and_a_session_that_does_not_exist_are_named()
    {
        UsageLedger ledger = Ledger();

        await Assert.ThrowsAsync<MalformedValueException>(() => ledger.ReadAsync(new UsageReadBody(Since: "03-12-2026"), Ct));
        Ag1Exception missing = await Assert.ThrowsAsync<Ag1Exception>(() => ledger.ReadAsync(new UsageReadBody(new SessionId(99)), Ct));
        Assert.Equal(ErrorCodes.EntityNotFound, missing.Code);
    }

    private static FakeTimeProvider Clock() => new(Now);

    private static UsageDayRow Row(string day, SessionId session, SessionId root, string provider, string model, long cost, long priced = 1, long atMost = 0) =>
        new(day, session, root, provider, model, priced > 0 ? "USD" : string.Empty, 1, 100, 10, 0, 20, 5, cost, priced, 0, atMost, Now);

    private UsageLedger Ledger(params UsageDayRow[] rows) =>
        new(new Rows(rows, new Dictionary<SessionId, SessionId?> { [Root] = null, [Child] = Root, [Other] = null }), new UsageLimitStore(_data.FullName), Clock());

    private sealed class Rows(IReadOnlyList<UsageDayRow> rows, IReadOnlyDictionary<SessionId, SessionId?> sessions) : IUsageRows
    {
        public ValueTask<IReadOnlyList<UsageDayRow>> ListAsync(SessionId? root, string fromDay, string untilDay, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<UsageDayRow>>([.. rows.Where(row => (root is null || row.RootSessionId == root) && string.CompareOrdinal(row.Day, fromDay) >= 0 && string.CompareOrdinal(row.Day, untilDay) <= 0)]);

        public ValueTask<(bool Exists, SessionId? Parent)> FindAsync(SessionId session, CancellationToken cancellationToken) =>
            ValueTask.FromResult(sessions.TryGetValue(session, out SessionId? parent) ? (true, parent) : (false, (SessionId?)null));
    }
}
