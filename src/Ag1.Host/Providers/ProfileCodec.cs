using System.Globalization;
using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Providers;

namespace Ag1.Host.Providers;

/// <summary>
/// The provider store's form of a profile and back (audit 2026-12-02, P1). Every profile read is checked with
/// <see cref="ProviderProfile.Check"/>, and an effort must be one of the words there are; the first problem is named with the
/// profile's place, so that the owner can find it.
/// </summary>
internal static class ProfileCodec
{
    private const string BuiltInResource = "Ag1.Host.Providers.BuiltInProfiles.json";

    /// <summary>The profiles this build ships, in order.</summary>
    /// <exception cref="InvalidOperationException">The build's own list is missing or not valid: a broken build.</exception>
    public static IReadOnlyList<ProviderProfile> BuiltIn { get; } = LoadBuiltIn();

    /// <summary>The store's text as its profiles and default; the first problem as a message when it is not valid.</summary>
    /// <exception cref="Ag1Exception">With <c>AG1-PRV-007</c>: the text is not a store, or a profile in it is not valid.</exception>
    public static (IReadOnlyList<ProviderProfile> Profiles, string? Default) Read(ReadOnlySpan<byte> utf8, string where)
    {
        ProviderFileBody file;
        try
        {
            file = JsonSerializer.Deserialize(utf8, ProviderJsonContext.Default.ProviderFileBody)
                ?? throw Invalid(where, "it is empty");
        }
        catch (JsonException malformed)
        {
            throw Invalid(where, $"it is not valid JSON of the store's form ({malformed.Message})");
        }

        if (file.Version != ProviderFileBody.CurrentVersion)
        {
            throw Invalid(where, string.Create(CultureInfo.InvariantCulture, $"its version is {file.Version}; this build reads version {ProviderFileBody.CurrentVersion}"));
        }

        var profiles = new List<ProviderProfile>();
        foreach ((ProfileEntry entry, int index) in (file.Profiles ?? []).Select(static (entry, index) => (entry, index)))
        {
            ProviderProfile profile = ToProfile(entry, string.Create(CultureInfo.InvariantCulture, $"{where}, profile {index + 1}"));
            if (profiles.Exists(known => string.Equals(known.Id, profile.Id, StringComparison.Ordinal)))
            {
                throw Invalid(where, $"two profiles have the id '{profile.Id}'");
            }

            profiles.Add(profile);
        }

        return (profiles, file.Default);
    }

    /// <summary>The store's text for <paramref name="profiles"/> and <paramref name="defaultId"/>.</summary>
    public static byte[] Write(IReadOnlyList<ProviderProfile> profiles, string? defaultId) =>
        JsonSerializer.SerializeToUtf8Bytes(new ProviderFileBody(ProviderFileBody.CurrentVersion, defaultId, [.. profiles.Select(ToEntry)]), ProviderJsonContext.Default.ProviderFileBody);

    /// <summary>The profile an entry states, checked.</summary>
    /// <exception cref="Ag1Exception">With <c>AG1-PRV-007</c>: the entry is not a valid profile.</exception>
    public static ProviderProfile ToProfile(ProfileEntry entry, string where)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ProviderProtocol protocol = entry.Protocol switch
        {
            ModelProtocols.Anthropic => ProviderProtocol.Anthropic,
            ModelProtocols.OpenAiCompat => ProviderProtocol.OpenAiCompat,
            ModelProtocols.OpenAiResponses => ProviderProtocol.OpenAiResponses,
            ModelProtocols.Gemini => ProviderProtocol.Gemini,
            _ => throw Invalid(where, $"its protocol is {ModelProtocols.Anthropic}, {ModelProtocols.OpenAiCompat}, {ModelProtocols.OpenAiResponses} or {ModelProtocols.Gemini}"),
        };
        (bool local, bool isPrivate) = (entry.Network ?? ModelNetworks.Public) switch
        {
            ModelNetworks.Public => (false, false),
            ModelNetworks.Local => (true, false),
            ModelNetworks.Private => (false, true),
            _ => throw Invalid(where, $"its network is {ModelNetworks.Public}, {ModelNetworks.Local} or {ModelNetworks.Private}"),
        };
        MaxTokensField field = entry.MaxTokensField switch
        {
            null or "max_tokens" => MaxTokensField.MaxTokens,
            "max_completion_tokens" => MaxTokensField.MaxCompletionTokens,
            _ => throw Invalid(where, "its max-tokens field is max_tokens or max_completion_tokens"),
        };
        if (entry.Effort is { } effort && !ModelEffortWords.TryParse(effort, out _))
        {
            throw Invalid(where, $"its effort is one of {string.Join(", ", ModelEffortWords.Every)}");
        }

        if (!Uri.TryCreate(entry.BaseUrl, UriKind.Absolute, out Uri? baseUrl))
        {
            throw Invalid(where, "its base URL is an absolute URL");
        }

        var profile = new ProviderProfile(
            entry.Id,
            protocol,
            baseUrl,
            entry.Model,
            entry.ContextWindow,
            entry.MaxOutputTokens,
            entry.Effort,
            entry.SecretRef,
            local,
            field,
            entry.PrefillTimeoutMs,
            entry.IdleTimeoutMs,
            entry.RefusalFallback == false ? RefusalFallback.Off : RefusalFallback.Default,
            isPrivate);
        return profile.Check() is { } problem ? throw Invalid(where, problem) : profile;
    }

    /// <summary>The entry that states <paramref name="profile"/>.</summary>
    public static ProfileEntry ToEntry(ProviderProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return new ProfileEntry(
            profile.Id,
            ModelProtocols.Of(profile.Protocol),
            profile.BaseUrl.OriginalString,
            profile.Model,
            profile.ContextWindow,
            profile.MaxOutputTokens,
            profile.Local ? ModelNetworks.Local : profile.Private ? ModelNetworks.Private : null,
            profile.SecretRef,
            profile.Effort,
            profile.MaxTokensField == MaxTokensField.MaxCompletionTokens ? "max_completion_tokens" : null,
            profile.PrefillTimeoutMs,
            profile.IdleTimeoutMs,
            profile.RefusalFallback == RefusalFallback.Off ? false : null);
    }

    /// <summary>The profile a <c>model.add</c> states, checked.</summary>
    /// <exception cref="Ag1Exception">With <c>AG1-PRV-007</c>: it is not a valid profile.</exception>
    public static ProviderProfile ToProfile(ModelAddBody body)
    {
        ArgumentNullException.ThrowIfNull(body);
        return ToProfile(new ProfileEntry(body.Id, body.Protocol, body.BaseUrl?.OriginalString ?? string.Empty, body.Model, body.ContextWindow, body.MaxOutputTokens, body.Network, body.SecretRef, body.Effort), $"the profile '{body.Id}'");
    }

    private static Ag1Exception Invalid(string where, string problem) =>
        new(ErrorCodes.ProviderProfileInvalid, $"{where} is not valid: {problem}.");

    private static IReadOnlyList<ProviderProfile> LoadBuiltIn()
    {
        using Stream stream = typeof(ProfileCodec).Assembly.GetManifestResourceStream(BuiltInResource)
            ?? throw new InvalidOperationException($"The build has no {BuiltInResource}.");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        try
        {
            (IReadOnlyList<ProviderProfile> profiles, string? defaultId) = Read(buffer.ToArray(), "the built-in profiles");
            return defaultId is null ? profiles : throw new InvalidOperationException("The built-in profiles name no default: the owner chooses one.");
        }
        catch (Ag1Exception broken)
        {
            throw new InvalidOperationException(broken.Message, broken);
        }
    }
}
