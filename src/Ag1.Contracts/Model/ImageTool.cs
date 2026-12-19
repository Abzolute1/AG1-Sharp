using Ag1.Domain.Providers;

namespace Ag1.Contracts.Model;

/// <summary>
/// Destinations the owner has enabled for this message. Native images require
/// a supported OpenAI Responses profile. A local renderer accepts no URLs or
/// credentials from the model. Nothing here is a standing session grant.
/// </summary>
/// <param name="Width">Requested local width in pixels.</param>
/// <param name="Height">Requested local height in pixels.</param>
/// <param name="LocalPort">The trusted loopback server, or null to disable the local tool.</param>
/// <param name="OpenAiModel">An explicitly enabled, billable image model, otherwise null.</param>
public sealed record ImageTool(int Width, int Height, int? LocalPort = null, string? OpenAiModel = null)
{
    /// <summary>The built-in Responses tool is only sent to the intended first-party endpoint.</summary>
    public bool NativeFor(ProviderProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return profile.Protocol == ProviderProtocol.OpenAiResponses && !profile.Local && !profile.Private
            && string.Equals(profile.Origin, "https://api.openai.com", StringComparison.Ordinal)
            && OpenAiModel is "gpt-image-2" or "gpt-image-2.5-flare" or "gpt-image-2.5-sunburst";
    }

    /// <summary>Set by the Host from the current owner's direct request, never by the model.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Required { get; init; }
}
