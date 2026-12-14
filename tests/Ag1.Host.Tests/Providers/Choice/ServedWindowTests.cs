using System.Text;
using Ag1.Domain.Providers;
using Ag1.Host.Providers;
using Ag1.Kernel;
using Ag1.Providers.OpenAi;
using Ag1.Testing.Providers;

namespace Ag1.Host.Tests.Providers.Choice;

/// <summary>
/// A local server's context window (plan revision 121, design notes C20): the <c>n_ctx</c> llama.cpp reports at
/// <c>/props</c> narrows a session's window when it is smaller than the profile's, and halves the output limit to fit; a larger
/// one, or none, leaves the profile's. The first live sweep found a local profile of 200,000 tokens against a server of 90,000.
/// </summary>
public sealed class ServedWindowTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("""{"default_generation_settings":{"n_ctx":90000},"total_slots":1}""", 90_000)]
    [InlineData("""{"n_ctx":4096}""", 4_096)]
    [InlineData("""{"default_generation_settings":{"n_ctx":1023}}""", null)]
    [InlineData("""{"default_generation_settings":{"n_ctx":10000001}}""", null)]
    [InlineData("""{"default_generation_settings":{"n_ctx":"90000"}}""", null)]
    [InlineData("""{"default_generation_settings":{}}""", null)]
    [InlineData("""[90000]""", null)]
    [InlineData("""not json""", null)]
    public void Only_a_number_within_a_profiles_bounds_is_taken_as_the_window(string body, int? expected) =>
        Assert.Equal(expected, ServedWindow.WindowOf(Encoding.UTF8.GetBytes(body)));

    [Fact]
    public async Task A_smaller_served_window_narrows_the_session_and_its_output_limit()
    {
        var egress = Answering("""{"default_generation_settings":{"n_ctx":90000}}""");
        HostProvider local = HostProvider.Create(ProviderProfile.LocalDefault, egress, TimeProvider.System);
        var host = new KernelOptions(new byte[32]);

        KernelOptions session = await local.OptionsForAsync(host, Ct);

        Assert.Equal((90_000, 90_000, 32_768), (session.Context.WindowTokens, session.Provider!.ContextWindow, session.Provider.MaxOutputTokens));
        Assert.Null(session.Provider.Check());
        Assert.EndsWith("/props", Assert.Single(egress.Sent).Uri.AbsolutePath, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_small_window_halves_the_output_limit_so_the_profile_stays_valid()
    {
        HostProvider local = HostProvider.Create(ProviderProfile.LocalDefault, Answering("""{"n_ctx":8192}"""), TimeProvider.System);

        KernelOptions session = await local.OptionsForAsync(new KernelOptions(new byte[32]), Ct);

        Assert.Equal((8_192, 4_096), (session.Provider!.ContextWindow, session.Provider.MaxOutputTokens));
        Assert.Null(session.Provider.Check());

        // The Kernel asks for no more than the narrowed profile allows (audit 2026-12-02 G5).
        Assert.Equal(4_096, session.MaxOutputTokens);
    }

    [Theory]
    [InlineData("""{"default_generation_settings":{"n_ctx":400000}}""", 200)]
    [InlineData("""{"default_generation_settings":{"n_ctx":90000}}""", 500)]
    [InlineData("""{}""", 200)]
    public async Task A_larger_window_no_window_or_no_answer_leaves_the_profiles_own(string body, int status)
    {
        HostProvider local = HostProvider.Create(ProviderProfile.LocalDefault, ScriptedEgress.Serving(Encoding.UTF8.GetBytes(body), status: status, contentType: "application/json"), TimeProvider.System);

        KernelOptions session = await local.OptionsForAsync(new KernelOptions(new byte[32]), Ct);

        Assert.Same(ProviderProfile.LocalDefault, session.Provider);
        Assert.Equal(200_000, session.Context.WindowTokens);
    }

    [Fact]
    public async Task A_remote_profile_never_asks()
    {
        var egress = Answering("""{"n_ctx":4096}""");
        HostProvider anthropic = HostProvider.Create(ProviderProfile.AnthropicDefault, egress, TimeProvider.System);

        KernelOptions session = await anthropic.OptionsForAsync(new KernelOptions(new byte[32]), Ct);

        Assert.Equal(1_000_000, session.Context.WindowTokens);
        Assert.Empty(egress.Sent);
    }

    [Fact]
    public async Task A_session_made_before_the_model_loaded_learns_its_window_at_a_later_turn()
    {
        // Audit 2026-12-02, P9: while the window is still the profile's fallback the server is asked again, at most once in five
        // seconds; once it answers, the next turn's options carry its window.
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        bool loaded = false;
        var egress = new ScriptedEgress((_, _) => Task.FromResult(loaded
            ? ScriptedEgress.Response(new MemoryStream("""{"default_generation_settings":{"n_ctx":90000}}"""u8.ToArray()), 200, "application/json")
            : ScriptedEgress.Response(new MemoryStream("""{"error":{"message":"Loading model","type":"unavailable_error"}}"""u8.ToArray()), 503, "application/json")));
        string data = Ag1.Testing.Manifest.TestManifest.CreateFolder("ag1s-window-");
        try
        {
            var models = new SessionModels(new ModelCatalog(new ModelStore(data), ProviderProfile.LocalDefault), new KernelOptions(new byte[32]), egress, time);
            Ag1.Domain.Ids.SessionId session = Ag1.Domain.Ids.SessionId.New(new Ag1.Testing.SequentialIdSource());

            KernelOptions created = await models.OptionsAsync(session, Ct);
            loaded = true;
            KernelOptions soon = await models.OptionsAsync(session, Ct);
            time.Advance(HostProvider.AskWindowAgainAfter);
            KernelOptions later = await models.OptionsAsync(session, Ct);

            Assert.Equal((200_000, 200_000, 90_000), (created.Context.WindowTokens, soon.Context.WindowTokens, later.Context.WindowTokens));
            Assert.Equal(2, egress.Sent.Count);
        }
        finally
        {
            Ag1.Testing.Manifest.TestManifest.DeleteFolder(data);
        }
    }

    private static ScriptedEgress Answering(string body) => ScriptedEgress.Serving(Encoding.UTF8.GetBytes(body), status: 200, contentType: "application/json");
}
