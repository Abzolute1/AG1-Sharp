using System.Security.Cryptography;
using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Hosting;
using Ag1.Desktop.Presentation.Shell;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// The providers as the Host has them (v11, stage D), over the provider setup's owner-only methods: <c>provider.list</c> (every provider
/// of the shipped catalog, connected or not, with its support, its check and its models), <c>provider.key.set</c> (the key checked with
/// the provider and kept, no second question), <c>provider.key.remove</c> and <c>provider.check</c>. A window that is not the owner's, or a
/// Host before the provider setup, is given what the older methods say: Anthropic, its key kept with <c>secret.set</c> after the owner
/// confirms it in the approval sheet, and the catalog's other providers as coming; the abilities say which, so the page says so too.
/// </summary>
public sealed class HostProviderDirectory : IProviderDirectory
{
    private const string Anthropic = "anthropic";

    private static readonly ProviderAbilities Older = new(ListsProviders: false, ChecksKeys: false, AsksToKeep: true, Checks: false);
    private static readonly ProviderAbilities Setup = new(ListsProviders: true, ChecksKeys: true, AsksToKeep: false, Checks: true);

    private readonly HostConnection _connection;

    public HostProviderDirectory(HostConnection connection)
    {
        _connection = connection;
    }

    /// <summary>The providers the catalog plans, which a Host before the provider setup has no adapter for.</summary>
    public static IReadOnlyList<(string Id, string Name)> Planned { get; } =
        [("openai", "OpenAI"), ("google", "Google"), ("xai", "xAI"), ("deepseek", "DeepSeek"), ("mistral", "Mistral"), ("openrouter", "OpenRouter")];

    /// <inheritdoc />
    public ProviderAbilities Abilities { get; private set; } = Older;

    /// <inheritdoc />
    public bool CanChange => _connection.IsOwner;

    /// <inheritdoc />
    public async Task<IReadOnlyList<ProviderInfo>> ListAsync(CancellationToken cancellationToken)
    {
        if (_connection.IsOwner)
        {
            try
            {
                ProviderListBody listed = await _connection.CallAsync<EmptyBody, ProviderListBody>(UiMethods.ProviderList, new EmptyBody(), cancellationToken).ConfigureAwait(false);
                Abilities = Setup;
                return [.. listed.Providers.Select(Info)];
            }
            catch (HostCallException older) when (string.Equals(older.Code, Ag1.Domain.Errors.ErrorCodes.UnknownKindOrMethod.Value, StringComparison.Ordinal))
            {
                // A Host before the provider setup: the older methods below.
            }
        }

        Abilities = Older;
        return await OlderListAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<ProviderAnswer> SetKeyAsync(string providerId, string key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (!ReferenceEquals(Abilities, Setup) && !string.Equals(providerId, Anthropic, StringComparison.Ordinal))
        {
            return new ProviderAnswer(false, "This Host cannot keep a key for that provider yet.");
        }

        byte[] bytes = Encoding.UTF8.GetBytes(key);
        try
        {
            if (!ReferenceEquals(Abilities, Setup))
            {
                _ = await _connection.CallAsync<SecretSetBody, SecretStatusBody>(UiMethods.SecretSet, new SecretSetBody("provider", providerId, bytes), cancellationToken).ConfigureAwait(false);
                return ProviderAnswer.Done;
            }

            ProviderBody kept = await _connection.CallAsync<ProviderSetKeyBody, ProviderBody>(UiMethods.ProviderSetKey, new ProviderSetKeyBody(providerId, bytes), cancellationToken).ConfigureAwait(false);
            return Answer(kept);
        }
        catch (HostCallException refused)
        {
            return new ProviderAnswer(false, refused.Message);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    /// <inheritdoc />
    public async Task<ProviderAnswer> RemoveKeyAsync(string providerId, CancellationToken cancellationToken)
    {
        try
        {
            if (ReferenceEquals(Abilities, Setup))
            {
                _ = await _connection.CallAsync<ProviderRefBody, ProviderBody>(UiMethods.ProviderRemoveKey, new ProviderRefBody(providerId), cancellationToken).ConfigureAwait(false);
            }
            else
            {
                _ = await _connection.CallAsync<SecretRefBody, SecretStatusBody>(UiMethods.SecretDelete, new SecretRefBody("provider", providerId), cancellationToken).ConfigureAwait(false);
            }

            return ProviderAnswer.Done;
        }
        catch (HostCallException refused)
        {
            return new ProviderAnswer(false, refused.Message);
        }
    }

    /// <inheritdoc />
    public async Task<ProviderAnswer> SetAddressAsync(Uri address, string key, string? existing, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(address);
        ArgumentNullException.ThrowIfNull(key);
        if (!ReferenceEquals(Abilities, Setup))
        {
            return new ProviderAnswer(false, "This version of the background service cannot add an address yet.");
        }

        byte[] bytes = Encoding.UTF8.GetBytes(key);
        try
        {
            ProviderBody kept = await _connection.CallAsync<ProviderSetKeyBody, ProviderBody>(UiMethods.ProviderSetKey, new ProviderSetKeyBody(existing ?? ProviderWords.AddServer, bytes, address), cancellationToken).ConfigureAwait(false);
            return Answer(kept);
        }
        catch (HostCallException refused)
        {
            return new ProviderAnswer(false, refused.Message);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    /// <inheritdoc />
    public async Task<ProviderAnswer> CheckAsync(string providerId, CancellationToken cancellationToken)
    {
        if (!ReferenceEquals(Abilities, Setup))
        {
            return new ProviderAnswer(false, "This Host cannot check a key with its provider yet.");
        }

        try
        {
            return Answer(await _connection.CallAsync<ProviderRefBody, ProviderBody>(UiMethods.ProviderCheck, new ProviderRefBody(providerId), cancellationToken).ConfigureAwait(false));
        }
        catch (HostCallException refused)
        {
            return new ProviderAnswer(false, refused.Message);
        }
    }

    /// <summary>A provider as the Host states it, in the page's terms: a server on this PC is the section's "On this PC".</summary>
    public static ProviderInfo Info(ProviderBody provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ProviderSupport support = provider.Support switch
        {
            ProviderWords.Planned => ProviderSupport.Planned,
            ProviderWords.Limited => ProviderSupport.Limited,
            _ => ProviderSupport.Ready,
        };
        string? problem = provider.Check is ProviderWords.CheckRefused or ProviderWords.CheckFailed
            ? provider.CheckWords ?? (string.Equals(provider.Check, ProviderWords.CheckRefused, StringComparison.Ordinal) ? "The provider refused the key." : "The check failed.")
            : null;
        return new ProviderInfo(provider.Id, provider.DisplayName, support, provider.Connected, [.. provider.Models.Where(static model => model.Shown).Select(static model => model.DisplayName)], provider.Tested, provider.CheckedAt, problem)
        {
            Local = string.Equals(provider.Kind, ProviderWords.Local, StringComparison.Ordinal),
            NeedsAddress = string.Equals(provider.Kind, ProviderWords.Address, StringComparison.Ordinal),
            ServerUrl = provider.ServerUrl,
            SupportNote = provider.SupportNote,
        };
    }

    /// <summary>What a key's check says: kept, kept though the provider could not be reached, or refused in the provider's words.</summary>
    private static ProviderAnswer Answer(ProviderBody provider) => provider.Check switch
    {
        ProviderWords.CheckRefused or ProviderWords.CheckFailed => new ProviderAnswer(false, provider.CheckWords ?? "The provider refused the key."),
        ProviderWords.CheckUnreachable => new ProviderAnswer(true, "Kept. " + provider.DisplayName + " could not be reached to check it; it is checked again when it is used."),
        _ => ProviderAnswer.Done,
    };

    private async Task<IReadOnlyList<ProviderInfo>> OlderListAsync(CancellationToken cancellationToken)
    {
        ModelListBody listed = await _connection.CallAsync<ModelListRequestBody, ModelListBody>(UiMethods.ModelList, new ModelListRequestBody(), cancellationToken).ConfigureAwait(false);

        // A window that is not the owner's is not told whether a key is kept: it shows none, and offers none.
        bool kept = _connection.IsOwner && (await _connection.CallAsync<SecretRefBody, SecretStatusBody>(UiMethods.SecretStatus, new SecretRefBody("provider", Anthropic), cancellationToken).ConfigureAwait(false)).Present;
        string[] models =
        [
            .. listed.Profiles.Where(static profile => string.Equals(profile.Protocol, ModelProtocols.Anthropic, StringComparison.Ordinal))
                .Select(static profile => ModelChoice.NameOf(profile.Model)).Distinct(StringComparer.Ordinal),
        ];
        return [new ProviderInfo(Anthropic, "Anthropic", ProviderSupport.Ready, kept, models, Tested: true), .. Planned.Select(static planned => new ProviderInfo(planned.Id, planned.Name, ProviderSupport.Planned, Connected: false, []))];
    }
}
