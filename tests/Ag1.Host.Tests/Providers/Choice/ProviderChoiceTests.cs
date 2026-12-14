using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Providers;
using Ag1.Host.Providers;
using Ag1.Kernel;
using Ag1.Providers.Anthropic;
using Ag1.Providers.OpenAi;
using Ag1.Testing.Providers;

namespace Ag1.Host.Tests.Providers.Choice;

/// <summary>
/// The Host's choice of provider (plan revision 68, design notes C1 and C3):
/// <c>AG1S_PROVIDER</c> names a built-in profile, or none when it is unset or blank, and anything else is refused with the
/// profiles there are; the profile's adapter, and its tokenizer when it is local; a session's options from the profile.
/// </summary>
public sealed class ProviderChoiceTests
{
    [Theory]
    [InlineData("local", "local")]
    [InlineData("anthropic", "anthropic")]
    [InlineData(" local ", "local")]
    public void AG1S_PROVIDER_names_a_built_in_profile(string named, string id)
    {
        HostOptions options = HostOptions.FromEnvironment(variable => string.Equals(variable, HostEnvironment.ProviderVariable, StringComparison.Ordinal) ? named : null);

        Assert.Equal(id, HostProvider.Choose(options.Provider)?.Id);
    }

    /// <summary>
    /// AC-5.10's "with <c>AG1S_OFFLINE=1</c>": the variable is what makes the Host offline, whose guard the egress and
    /// Host tests show with the option set; only the value 1 turns it on.
    /// </summary>
    [Theory]
    [InlineData("1", true)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("0", false)]
    public void AG1S_OFFLINE_set_to_1_makes_the_Host_offline(string? value, bool offline)
    {
        HostOptions options = HostOptions.FromEnvironment(variable => string.Equals(variable, HostEnvironment.OfflineVariable, StringComparison.Ordinal) ? value : null);

        Assert.Equal(offline, options.Offline);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Unset_or_blank_it_names_none(string? named)
    {
        HostOptions options = HostOptions.FromEnvironment(variable => string.Equals(variable, HostEnvironment.ProviderVariable, StringComparison.Ordinal) ? named : null);

        Assert.Null(options.Provider);
        Assert.Null(HostProvider.Choose(named));
    }

    [Theory]
    [InlineData("openai")]
    [InlineData("Local")]
    [InlineData("local,anthropic")]
    public void Any_other_name_is_refused_with_the_profiles_there_are(string named)
    {
        Ag1Exception refused = Assert.Throws<Ag1Exception>(() => HostProvider.Choose(named));

        Assert.Equal(ErrorCodes.ProviderProfileInvalid, refused.Code);
        Assert.Contains("AG1S_PROVIDER", refused.Message, StringComparison.Ordinal);
        Assert.Contains("local, anthropic, claude-fable-5-2, claude-sonnet-5-5, claude-haiku-5-5", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Each_profile_has_the_adapter_of_its_protocol_and_only_a_local_one_has_a_tokenizer()
    {
        HostProvider local = HostProvider.Create(ProviderProfile.LocalDefault, ScriptedEgress.Serving([]), TimeProvider.System);
        HostProvider anthropic = HostProvider.Create(ProviderProfile.AnthropicDefault, ScriptedEgress.Serving([]), TimeProvider.System);

        Assert.IsType<OpenAiCompatProvider>(local.Model);
        Assert.IsType<LocalTokenizer>(local.Tokens);
        Assert.IsType<AnthropicProvider>(anthropic.Model);
        Assert.Null(anthropic.Tokens);
    }

    [Fact]
    public void A_profile_that_is_not_valid_is_refused()
    {
        ProviderProfile plain = ProviderProfile.AnthropicDefault with { BaseUrl = new Uri("http://api.anthropic.com") };

        Ag1Exception refused = Assert.Throws<Ag1Exception>(() => HostProvider.Create(plain, ScriptedEgress.Serving([]), TimeProvider.System));

        Assert.Equal(ErrorCodes.ProviderProfileInvalid, refused.Code);
    }

    [Fact]
    public void A_session_of_the_provider_runs_with_its_profile_id_model_and_window_and_calibrates()
    {
        var host = new KernelOptions(new byte[32]) { MaxOutputTokens = 4_096 };
        HostProvider anthropic = HostProvider.Create(ProviderProfile.AnthropicDefault, ScriptedEgress.Serving([]), TimeProvider.System);

        KernelOptions session = anthropic.OptionsFrom(host);

        Assert.Same(ProviderProfile.AnthropicDefault, session.Provider);
        Assert.Equal(("anthropic", "claude-opus-5-5", 1_000_000, true), (session.ModelProfile, session.Model, session.Context.WindowTokens, session.CalibrateTokens));
        Assert.Equal(host.Context with { WindowTokens = 1_000_000 }, session.Context);
        Assert.False(host.CalibrateTokens);

        // The output limit is the profile's, up to the Kernel's ceiling, not the Host's default (audit 2026-12-02 G5); a profile that states
        // no ceiling of its own keeps the usual 32,768 when the absolute ceiling rose to 65,536 for Qwen 4 (row D-P8-105).
        Assert.Equal(KernelOptions.UsualOutputCeiling, session.MaxOutputTokens);
        Assert.Equal(32_768, session.MaxOutputTokens);
        Assert.Equal(1_000, HostProvider.Create(ProviderProfile.AnthropicDefault with { MaxOutputTokens = 1_000 }, ScriptedEgress.Serving([]), TimeProvider.System).OptionsFrom(host).MaxOutputTokens);
    }
}
