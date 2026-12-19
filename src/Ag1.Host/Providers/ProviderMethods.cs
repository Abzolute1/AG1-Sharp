using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Secrets;
using Ag1.Host.Providers.Catalog;

namespace Ag1.Host.Providers;

/// <summary>
/// <c>provider.list</c>, <c>provider.key.set</c>, <c>provider.key.remove</c> and <c>provider.check</c> (provider setup of 2026-12-03), all
/// owner only, which the router checks before any of them runs. A key arrives only in <c>provider.key.set</c>, from the owner's own
/// window: that is the owner's authorisation, so nothing more is asked. It is told to the redactor at once, checked with the provider's
/// free endpoint under a one-time reference while it is held in memory only, then stored in the vault, or refused with the provider's
/// own words; its bytes and characters are cleared either way. No answer carries it, nor anything derived from it but the vault's
/// fingerprint.
/// </summary>
internal sealed class ProviderMethods(SessionModels models, ProviderDirectory directory, StagingVault staging, ISecretStore secrets, Func<CancellationToken, Task> advance)
{
    private static readonly UTF8Encoding Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Every provider of the catalog, then every server found on this PC.</summary>
    public async Task<ProviderListBody> ListAsync(CancellationToken cancellationToken)
    {
        await models.RefreshAsync(cancellationToken).ConfigureAwait(false);
        return new ProviderListBody([.. directory.Snapshot().Providers.Select(Body)]);
    }

    /// <summary>Checks the owner's key and stores it, and answers the provider as it now stands.</summary>
    /// <exception cref="Ag1Exception">
    /// No such provider (<c>AG1-JRN-016</c>); the key or address is not one (<c>AG1-VLT-001</c>, <c>AG1-PRV-007</c>); the provider refused
    /// it (<c>AG1-PRV-020</c>, with its own words); the vault refused it.
    /// </exception>
    public async Task<ProviderBody> SetKeyAsync(ProviderSetKeyBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        Memory<byte> bytes = MemoryMarshal.AsMemory(body.KeyBase64);
        char[] chars = [];
        bool entered = false;
        try
        {
            await directory.Changes.WaitAsync(cancellationToken).ConfigureAwait(false);
            entered = true;
            directory.Store.EnsureWritable();
            CatalogProvider provider = (string.Equals(body.ProviderId, ProviderWords.AddServer, StringComparison.Ordinal)
                ? directory.Catalog.Find(CustomServers.Template)
                : CustomServers.Find(directory.Catalog, directory.Store, body.ProviderId))?.Provider
                ?? throw new Ag1Exception(ErrorCodes.EntityNotFound, $"There is no provider '{body.ProviderId}'; there are {string.Join(", ", ShippedCatalog.Order)}.");
            bool address = string.Equals(provider.Kind, ProviderWords.Address, StringComparison.Ordinal);
            Uri baseUrl = BaseUrlOf(provider, body.BaseUrl);
            if (address)
            {
                provider = CustomServers.ForSave(directory.Catalog, directory.Store, body.ProviderId, baseUrl);
            }

            chars = Decode(bytes.Span);
            (int start, int length) = Trimmed(chars);
            bool empty = length == 0;
            if (empty && !address)
            {
                throw new Ag1Exception(ErrorCodes.SecretInvalid, "The key is empty; nothing was stored.");
            }

            using var value = new SecretValue(chars.AsSpan(start, length));
            if (!empty)
            {
                // Checked as the vault checks a key before anything is sent, so that a key too short to be redacted is never sent.
                _ = await secrets.FingerprintAsync(SecretNames.ProviderKind, provider.Id, value, cancellationToken).ConfigureAwait(false);
            }

            CheckResult result;
            using (StagingVault.Staged staged = staging.Stage(value))
            {
                result = await KeyCheck.RunAsync(directory.Egress, directory.Time, provider, baseUrl, ProviderDirectory.ScopeOf(provider, baseUrl), empty ? null : staged.Reference, cancellationToken).ConfigureAwait(false);
            }

            // A failed custom probe must not retire a working key, including when the server is offline.
            if (result.Check is ProviderWords.CheckRefused || (address && result.Check is not ProviderWords.CheckOk))
            {
                throw new Ag1Exception(ErrorCodes.ProviderAuthentication, $"{provider.DisplayName} did not accept it, so nothing was stored: {result.Words ?? "no reason given"}.");
            }

            await CommitChangeAsync(provider.Id, empty ? null : value,
                () => directory.Record(provider.Id, result, keySaved: !empty, address ? baseUrl.AbsoluteUri : null), cancellationToken).ConfigureAwait(false);
            return await AfterChangeAsync(provider.Id, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes.Span);
            Array.Clear(chars);
            if (entered)
            {
                directory.Changes.Release();
            }
        }
    }

    /// <summary>Removes a provider's key from the vault; its models leave the picker.</summary>
    public async Task<ProviderBody> RemoveKeyAsync(ProviderRefBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        await directory.Changes.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            directory.Store.EnsureWritable();
            ProviderView before = directory.Snapshot().Provider(body.ProviderId)
                ?? throw new Ag1Exception(ErrorCodes.EntityNotFound, $"There is no provider '{body.ProviderId}' with a key.");
            if (string.Equals(before.Kind, ProviderWords.Local, StringComparison.Ordinal))
            {
                throw new Ag1Exception(ErrorCodes.EntityNotFound, "A discovered local server has no stored key.");
            }

            await CommitChangeAsync(before.Id, null,
                () => directory.Store.Update(before.Id, record => string.Equals(before.Kind, ProviderWords.Address, StringComparison.Ordinal) ? new ProviderRecord()
                    : new ProviderRecord(TestedAt: record.TestedAt)), cancellationToken).ConfigureAwait(false);
            return await AfterChangeAsync(before.Id, CancellationToken.None, before).ConfigureAwait(false);
        }
        finally
        {
            directory.Changes.Release();
        }
    }

    private async Task CommitChangeAsync(string id, SecretValue? replacement, Action save, CancellationToken cancellationToken)
    {
        directory.Store.PrepareChange();
        try
        {
            await CommitKeyAsync(staging, secrets, id, replacement, save, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            directory.KeysChanged();
        }
    }

    // The caller holds the provider change lock. Once the vault starts writing, finish
    // the local commit or compensation even if the original client has disconnected.
    internal static async Task CommitKeyAsync(ISecretVault vault, ISecretStore store, string id, SecretValue? replacement, Action save, CancellationToken cancellationToken)
    {
        using SecretValue? previous = await vault.TryGetAsync(id, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            await WriteKeyAsync(store, id, replacement).ConfigureAwait(false);
            save();
        }
        catch (Exception failure)
        {
            try
            {
                await WriteKeyAsync(store, id, previous).ConfigureAwait(false);
            }
            catch (Exception rollback)
            {
                throw new Ag1Exception(ErrorCodes.VaultFailed, "The provider change failed and its previous key could not be restored. Check the provider before using it.", new AggregateException(failure, rollback));
            }

            throw;
        }
    }

    private static async Task WriteKeyAsync(ISecretStore store, string id, SecretValue? value)
    {
        if (value is null)
        {
            _ = await store.DeleteAsync(SecretNames.ProviderKind, id, CancellationToken.None).ConfigureAwait(false);
        }
        else
        {
            _ = await store.SetAsync(SecretNames.ProviderKind, id, value, CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>Checks a provider's stored key, or a server on this PC, again, and reads its list of models.</summary>
    public async Task<ProviderBody> CheckAsync(ProviderRefBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        return Body(await directory.CheckAsync(body.ProviderId, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>A provider as the Settings page shows it.</summary>
    public static ProviderBody Body(ProviderView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        ProviderRecord record = view.Record;
        return new ProviderBody(
            view.Id,
            view.DisplayName,
            view.Kind,
            view.Support,
            view.NeedsKey,
            view.Connected,
            record.TestedAt is not null,
            view.Origin,
            [.. view.Models.Select(ModelInfos.Of)],
            view.SupportNote,
            view.Fingerprint,
            record.KeySavedAt,
            record.CheckedAt,
            record.Check,
            record.CheckWords,
            record.ModelsFetchedAt,
            view.Kind is ProviderWords.Address && Uri.TryCreate(record.BaseUrl, UriKind.Absolute, out Uri? address) ? address : null);
    }

    /// <summary>
    /// The base URL of a provider: the catalog's; for an address, the owner's, which must be absolute, without user information, query or
    /// fragment, and https on 443 unless it is on this PC or the owner's network.
    /// </summary>
    private static Uri BaseUrlOf(CatalogProvider provider, Uri? given)
    {
        if (!string.Equals(provider.Kind, ProviderWords.Address, StringComparison.Ordinal))
        {
            return given is null ? new Uri(provider.BaseUrl!) : throw new Ag1Exception(ErrorCodes.ProviderProfileInvalid, $"{provider.DisplayName}'s address is the catalog's; an address is given only for '{ProviderWords.Address}'-kind providers.");
        }

        if (given is not { IsAbsoluteUri: true } || given.UserInfo.Length > 0 || given.Query.Length > 0 || given.Fragment.Length > 0
            || !(string.Equals(given.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal) || string.Equals(given.Scheme, Uri.UriSchemeHttp, StringComparison.Ordinal)))
        {
            throw new Ag1Exception(ErrorCodes.ProviderProfileInvalid, "The address is an http or https URL without user information, query or fragment, such as https://llm.example.com/v1.");
        }

        (bool local, bool isPrivate) = DirectoryBuilder.NetworkOf(given);
        return local || isPrivate || (string.Equals(given.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal) && given.Port == 443)
            ? given
            : throw new Ag1Exception(ErrorCodes.ProviderProfileInvalid, "An address on the internet is https on port 443; http is for this PC or your own network.");
    }

    /// <summary>Where the key starts and how long it is without the white space a paste brings around it.</summary>
    private static (int Start, int Length) Trimmed(char[] chars)
    {
        int start = 0;
        int end = chars.Length;
        while (start < end && char.IsWhiteSpace(chars[start]))
        {
            start++;
        }

        while (end > start && char.IsWhiteSpace(chars[end - 1]))
        {
            end--;
        }

        return (start, end - start);
    }

    private static char[] Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > SecretNames.MaxValueBytes)
        {
            throw new Ag1Exception(ErrorCodes.SecretInvalid, "The key is longer than a key can be; nothing was stored.");
        }

        try
        {
            char[] chars = new char[Strict.GetCharCount(bytes)];
            Strict.GetChars(bytes, chars);
            return chars;
        }
        catch (DecoderFallbackException error)
        {
            throw new Ag1Exception(ErrorCodes.SecretInvalid, "A key is UTF-8 text; nothing was stored.", error);
        }
    }

    /// <summary>After a key changed: the journal recorded it on its own stream; the vault and the providers are read again.</summary>
    private async Task<ProviderBody> AfterChangeAsync(string providerId, CancellationToken cancellationToken, ProviderView? removed = null)
    {
        await advance(cancellationToken).ConfigureAwait(false);
        await models.RefreshAsync(cancellationToken).ConfigureAwait(false);
        if (directory.Snapshot().Provider(providerId) is { } current)
        {
            return Body(current);
        }

        if (removed is not null)
        {
            return Body(removed with { Connected = false, Record = new ProviderRecord(), Fingerprint = null, Models = [] });
        }

        throw new Ag1Exception(ErrorCodes.ProviderProfileInvalid, "The saved server could not be read. Refresh the provider list.");
    }
}
