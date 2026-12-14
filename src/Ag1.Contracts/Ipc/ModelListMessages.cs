using Ag1.Domain.Ids;

namespace Ag1.Contracts.Ipc;

/// <summary>
/// The request of <c>model.list</c> (audit 2026-12-02, P1): for the session it names, or for new sessions. An empty body, as
/// clients before it send, asks for new sessions.
/// </summary>
/// <param name="SessionId">The session whose model is asked about; null for the default of new sessions.</param>
public sealed record ModelListRequestBody(SessionId? SessionId = null);

/// <summary>
/// The response of <c>model.list</c>, <c>model.set</c>, <c>model.add</c> and <c>model.remove</c> (plan revision 86, row D-P6-16;
/// design notes C31; audit 2026-12-02, P1): the provider profiles the Host knows and the one in use. Read-only,
/// and open to <c>automation</c>. No key's reference, value or presence is in it; a key's presence is <c>secret.status</c>.
/// </summary>
/// <param name="Profiles">
/// The profiles, in order: a profile composed for a test first when it is not built in, then the built-in ones (an owner's profile
/// of the same id in their place), then the owner's own.
/// </param>
/// <param name="InUse">
/// The id of the profile in use: the session's when the request named one, else the default of new sessions; null when there is
/// none, and the session or the Host's sessions cannot talk to a model until one is chosen.
/// </param>
/// <param name="Default">The id of the default of new sessions; null when none is chosen (P1).</param>
/// <param name="SessionId">The session the answer is about; absent for new sessions (P1).</param>
/// <param name="Effort">
/// The effort the session, or new sessions, asks for: the one chosen with <c>model.set</c>, else the profile's, else <c>high</c>;
/// absent when no profile is in use (P11).
/// </param>
/// <param name="Fixed">True when <c>AG1S_PROVIDER</c> fixes the default of new sessions for this run of the Host (P1); absent otherwise.</param>
/// <param name="Problem">
/// What is wrong with the owner's store, <c>providers.json</c>, in words, when it cannot be read (P1): the built-in profiles are
/// listed and nothing is written to the store until it is fixed. Absent when it is fine.
/// </param>
/// <param name="Models">
/// What the picker shows of each profile (provider setup of 2026-12-03), by <see cref="ModelInfoBody.Id"/>, the profile's id: name,
/// provider, reasoning levels, support, whether it is shown and available now. Absent from a Host before it.
/// </param>
public sealed record ModelListBody(
    IReadOnlyList<ModelProfileBody> Profiles,
    string? InUse = null,
    string? Default = null,
    SessionId? SessionId = null,
    string? Effort = null,
    bool? Fixed = null,
    string? Problem = null,
    IReadOnlyList<ModelInfoBody>? Models = null);

/// <summary>One provider profile, as the Host states it.</summary>
/// <param name="Id">The profile's id.</param>
/// <param name="Protocol">Its wire protocol, one of <see cref="ModelProtocols"/>.</param>
/// <param name="Model">The model's name.</param>
/// <param name="ContextWindow">The model's context window in tokens.</param>
/// <param name="MaxOutputTokens">The most tokens one answer may have.</param>
/// <param name="Local">Whether the model runs on this machine, reached on loopback only.</param>
/// <param name="Origin">Where requests go: the base URL's scheme, host and port.</param>
/// <param name="NeedsKey">Whether the provider needs a key.</param>
/// <param name="PrefillTimeoutMs">The longest wait for the first byte, as in force.</param>
/// <param name="IdleTimeoutMs">The longest wait between two bytes, as in force.</param>
/// <param name="Effort">The effort the provider is asked for; null when the profile names none.</param>
/// <param name="Served">
/// For the local profile in use: the model its server reports at <c>/v1/models</c> (plan revision 89, C34); null otherwise or
/// when it does not answer. Shown, never trusted.
/// </param>
/// <param name="Private">True when the model runs on the owner's own network, reached on private addresses only (P1); absent otherwise.</param>
/// <param name="BuiltIn">True for a profile this build ships (P1); absent for the owner's own and a composed one.</param>
public sealed record ModelProfileBody(
    string Id,
    string Protocol,
    string Model,
    int ContextWindow,
    int MaxOutputTokens,
    bool Local,
    string Origin,
    bool NeedsKey,
    int PrefillTimeoutMs,
    int IdleTimeoutMs,
    string? Effort = null,
    string? Served = null,
    bool? Private = null,
    bool? BuiltIn = null);

/// <summary>The words of a profile's wire protocol in <c>model.list</c>.</summary>
public static class ModelProtocols
{
    /// <summary>The Anthropic Messages API.</summary>
    public const string Anthropic = "anthropic";

    /// <summary>OpenAI-compatible Chat Completions.</summary>
    public const string OpenAiCompat = "openAiCompat";

    /// <summary>OpenAI's Responses API (native adapters of 2026-12-03).</summary>
    public const string OpenAiResponses = "openAiResponses";

    /// <summary>Google's Gemini API (native adapters of 2026-12-03).</summary>
    public const string Gemini = "gemini";

    /// <summary>The word of <paramref name="protocol"/>.</summary>
    public static string Of(Ag1.Domain.Providers.ProviderProtocol protocol) => protocol switch
    {
        Ag1.Domain.Providers.ProviderProtocol.Anthropic => Anthropic,
        Ag1.Domain.Providers.ProviderProtocol.OpenAiResponses => OpenAiResponses,
        Ag1.Domain.Providers.ProviderProtocol.Gemini => Gemini,
        _ => OpenAiCompat,
    };
}
