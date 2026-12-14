using System.Globalization;
using Ag1.Domain.Providers;

namespace Ag1.LiveSmoke;

/// <summary>
/// The owner's hard limits, checked in code three times: on the settings before anything starts, on the profile the Host is composed
/// with, and on every request body just before it would be sent. Each check names the first thing wrong, or answers null.
/// </summary>
internal static class GuardRails
{
    /// <summary>The one address every request goes to.</summary>
    public static readonly Uri Endpoint = new("https://api.anthropic.com/v1/messages");

    /// <summary>The first thing wrong with <paramref name="settings"/>.</summary>
    public static string? Check(GateSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!string.Equals(settings.Model, GateLimits.Model, StringComparison.Ordinal))
        {
            return $"the model is {GateLimits.Model} and nothing else; '{settings.Model}' was asked for";
        }

        if (!string.Equals(settings.Effort, GateLimits.Effort, StringComparison.Ordinal))
        {
            return $"the effort is exactly {GateLimits.Effort}; '{settings.Effort}' was asked for";
        }

        long budgetCap = settings.Extended ? GateLimits.ExtendedBudgetCap : GateLimits.BudgetCap;
        int requestCap = settings.Extended ? GateLimits.ExtendedMaxRequestsCap : GateLimits.MaxRequestsCap;
        string which = settings.Extended ? "the extended run's" : "the";
        if (settings.Budget < 1 || settings.Budget > budgetCap)
        {
            return Invariant($"{which} budget is 1 to {budgetCap} weighted tokens (a ceiling of {GateLimits.Usd(GateLimits.CeilingUsd(budgetCap))}); {settings.Budget} was asked for");
        }

        if (settings.MaxRequests < 1 || settings.MaxRequests > requestCap)
        {
            return Invariant($"{which} request limit is 1 to {requestCap}; {settings.MaxRequests} was asked for");
        }

        if (settings.MaxTokens is < 1 or > GateLimits.MaxTokensCap)
        {
            return Invariant($"max_tokens is 1 to {GateLimits.MaxTokensCap}; {settings.MaxTokens} was asked for");
        }

        string data = Path.GetFullPath(settings.DataDirectory);
        string user = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Ag1.Contracts.Ipc.HostEnvironment.DefaultDirectoryName);
        return data.StartsWith(Path.TrimEndingDirectorySeparator(user), StringComparison.OrdinalIgnoreCase)
            ? $"the data folder may not be the user's own AG1 Sharp data ({user})"
            : null;
    }

    /// <summary>The profile the Host is composed with: the settings' model and effort, no refusal fallback to another model.</summary>
    public static ProviderProfile Profile(GateSettings settings) => Profile(settings, GateLimits.Model, 1_000_000);

    /// <summary>
    /// The profile <paramref name="id"/> with a context window of <paramref name="window"/>, otherwise the gate's own: the one model,
    /// effort, endpoint and key, no refusal fallback. Scenarios h and i talk to one with <see cref="GateLimits.SmallWindow"/>.
    /// </summary>
    public static ProviderProfile Profile(GateSettings settings, string id, int window)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return new ProviderProfile(
            id,
            ProviderProtocol.Anthropic,
            new Uri("https://api.anthropic.com"),
            settings.Model,
            ContextWindow: window,
            MaxOutputTokens: settings.MaxTokens,
            Effort: settings.Effort,
            SecretRef: "anthropic",
            RefusalFallback: RefusalFallback.Off);
    }

    /// <summary>The first thing wrong with <paramref name="profile"/>.</summary>
    public static string? Check(ProviderProfile profile, GateSettings settings)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(settings);
        if (profile.Protocol != ProviderProtocol.Anthropic || !string.Equals(profile.Origin, "https://api.anthropic.com", StringComparison.Ordinal))
        {
            return "the profile is not the Anthropic API's";
        }

        if (!string.Equals(profile.Model, GateLimits.Model, StringComparison.Ordinal) || !string.Equals(profile.Effort, GateLimits.Effort, StringComparison.Ordinal) || !string.Equals(profile.SecretRef, "anthropic", StringComparison.Ordinal))
        {
            return $"the profile names {profile.Model} at effort {profile.Effort ?? "(none)"}, not {GateLimits.Model} at {GateLimits.Effort}";
        }

        if (profile.RefusalFallback != RefusalFallback.Off)
        {
            return "the profile lets a refusal fall back to another model";
        }

        return profile.MaxOutputTokens > settings.MaxTokens || profile.Check() is not null ? "the profile's output limit or shape is not the gate's" : null;
    }

    /// <summary>The first thing wrong with a request about to be sent.</summary>
    public static string? Check(EgressRequest request, RequestFacts facts, GateSettings settings)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(settings);
        if (!string.Equals(request.Method, "POST", StringComparison.Ordinal) || request.Uri != Endpoint)
        {
            return $"only POST {Endpoint} is sent; this was {request.Method} {request.Uri}";
        }

        if (!string.Equals(facts.Model, GateLimits.Model, StringComparison.Ordinal))
        {
            return $"the request names the model '{facts.Model}', not {GateLimits.Model}";
        }

        if (!string.Equals(facts.Effort, GateLimits.Effort, StringComparison.Ordinal))
        {
            return $"the request asks for effort '{facts.Effort ?? "(none: the model's default)"}', not {GateLimits.Effort}";
        }

        if (facts.MaxTokens is not { } limit || limit < 1 || limit > settings.MaxTokens)
        {
            return Invariant($"the request's max_tokens is {facts.MaxTokens}, not 1 to {settings.MaxTokens}");
        }

        if (facts.Fallbacks)
        {
            return "the request asks for a fallback to another model";
        }

        return facts.Stream ? null : "the request is not streamed";
    }

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
