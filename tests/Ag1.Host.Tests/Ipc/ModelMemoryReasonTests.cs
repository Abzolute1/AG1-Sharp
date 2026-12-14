using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;
using Ag1.Domain.Providers;
using Ag1.Host.Events;
using Ag1.Host.Tests.Support;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// The sentence on a model's working memory for the Settings page (2026-12-03): the most recent session of the model that has sent a
/// request and follows the model's setting speaks for it; with none, under Auto, where Auto starts and why, for a model on this PC or in
/// the cloud; nothing for a fixed mode without a session. Read through <c>context.mode.read</c> of a model.
/// </summary>
public sealed class ModelMemoryReasonTests
{
    private static readonly SessionId Older = new(1), Own = new(2), Silent = new(3);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_most_recent_session_that_follows_the_model_and_has_sent_a_request_speaks_for_it()
    {
        var asked = new List<SessionId>();

        string? reason = await ModelMemoryReason.OfAsync(
            ProviderProfile.LocalDefault,
            "auto",
            [(Older, 5), (Own, 9), (Silent, 7)],
            session => session != Own,
            (session, _) =>
            {
                asked.Add(session);
                return Task.FromResult(View(session, sent: session == Older, "Kept at 52K: the model reads back little."));
            },
            Ct);

        Assert.Equal("Kept at 52K: the model reads back little.", reason);
        Assert.Equal([Silent, Older], asked);
    }

    [Fact]
    public async Task With_no_session_Auto_says_where_it_starts_for_the_model_and_a_fixed_mode_says_nothing()
    {
        ProviderProfile small = ProviderProfile.LocalDefault with { ContextWindow = 32_768, MaxOutputTokens = 4_096 };

        string? local = await Without(ProviderProfile.LocalDefault, "auto");
        string? cloud = await Without(ProviderProfile.AnthropicDefault, "auto");
        string? tight = await Without(small, "auto");
        string? lean = await Without(ProviderProfile.LocalDefault, "lean");

        Assert.Equal("Starts at 48K for a model on this PC and adjusts as each session shows what it needs.", local);
        Assert.Equal("Starts at 64K for a cloud model and adjusts as each session shows what it needs.", cloud);
        Assert.Equal("Starts at 20K, most of this model's window, and adjusts as each session shows what it needs.", tight);
        Assert.Null(lean);
    }

    [Fact]
    public async Task A_model_s_setting_is_read_with_its_sentence_and_a_session_s_without_one()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();

        ContextModeBody auto = await owner.CallAsync<ContextModeReadBody, ContextModeBody>(ContextMethods.ModeRead, new ContextModeReadBody("local"));
        await owner.CallAsync<ContextModeSetBody, ContextModeBody>(ContextMethods.ModeSet, new ContextModeSetBody("lean", Profile: "local"));
        ContextModeBody lean = await owner.CallAsync<ContextModeReadBody, ContextModeBody>(ContextMethods.ModeRead, new ContextModeReadBody("local"));
        ContextModeBody fallback = await owner.CallAsync<ContextModeReadBody, ContextModeBody>(ContextMethods.ModeRead, new ContextModeReadBody());

        Assert.Equal(("auto", "Starts at 48K for a model on this PC and adjusts as each session shows what it needs."), (auto.Mode, auto.Reason));
        Assert.Equal(("lean", (string?)null), (lean.Mode, lean.Reason));
        Assert.Null(fallback.Reason);
    }

    private static Task<string?> Without(ProviderProfile profile, string mode) =>
        ModelMemoryReason.OfAsync(profile, mode, [], static _ => true, static (_, _) => throw new InvalidOperationException("no session is read"), Ct);

    private static ContextViewBody View(SessionId session, bool sent, string reason) =>
        new(session, sent, "auto", 52_000, 31_200, sent ? reason : "Nothing has been sent to the model yet.", 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
}
