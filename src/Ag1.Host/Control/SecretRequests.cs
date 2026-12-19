using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.Secrets;
using Ag1.Domain.StateMachines;
using Ag1.Host.Mcp.Catalog;
using Ag1.Host.Pipes;
using Ag1.Journal;
using Ag1.Kernel.Sessions;

namespace Ag1.Host.Control;

/// <summary>
/// Storing and removing a secret, each asked of the owner who sent it in the approval dialog (SI-11, "secret entry";
/// plan revision 91, design notes C35). The question shows the secret's kind and name, the new value's
/// fingerprint and what it replaces, never a value. The approval is spent alone on the policy stream before the vault
/// changes; a removal of nothing asks nothing.
/// </summary>
internal sealed class SecretRequests(HostControl control, JournalReader reader, IConditionalSecretStore store, CatalogPending pending, GitHub.GitHubConnector? gitHub = null)
{
    /// <summary>Asks, then stores <paramref name="value"/>.</summary>
    public async Task<SecretStatus> SetAsync(ClientConnection from, string kind, string name, SecretValue value, CancellationToken cancellationToken, bool checkGitHub = false, bool forMcpRegistration = false)
    {
        if (checkGitHub && (gitHub is null || !string.Equals(kind, SecretNames.ProviderKind, StringComparison.Ordinal) || !string.Equals(name, GitHub.GitHubApi.SecretRef, StringComparison.Ordinal)))
        {
            throw new Ag1Exception(ErrorCodes.GitHubUnavailable, "Connect to GitHub online to verify a new token. Nothing was saved.");
        }

        if (forMcpRegistration && (checkGitHub || !string.Equals(kind, SecretNames.ProviderKind, StringComparison.Ordinal) || !CatalogPending.IsManual(name)))
        {
            throw new Ag1Exception(ErrorCodes.McpRegistrationInvalid, "An MCP setup key needs a fresh reference from Add server.");
        }

        int? generation = checkGitHub ? gitHub?.Generation : null;
        string fingerprint = await store.FingerprintAsync(kind, name, value, cancellationToken).ConfigureAwait(false);
        SecretStatus now = await store.StatusAsync(kind, name, cancellationToken).ConfigureAwait(false);
        if (forMcpRegistration && now.Present)
        {
            throw new Ag1Exception(ErrorCodes.McpRegistrationInvalid, "This MCP setup key is already in use. Try Add server again to create a fresh reference.");
        }

        await AskAsync(
            from,
            ApprovalSubjects.SecretSet,
            kind,
            name,
            fingerprint,
            [
                new ApprovalField("Secret", $"{kind}/{name}"),
                new ApprovalField("Fingerprint", $"{fingerprint}; the value itself is never shown"),
                new ApprovalField("Replaces", now.Present ? $"the value set now, fingerprint {now.Fingerprint}" : "nothing; no value is set"),
                new ApprovalField("Kept", forMcpRegistration ? "In your Windows vault for this server. If setup stops before the server is saved, AG1 Sharp checks and removes the unused key on the next start." : checkGitHub ? "Checked with api.github.com first. Only an accepted token replaces the current GitHub sign-in and removes its refresh token." : "by the Host, for your Windows account on this PC: in Windows Credential Manager, or protected by DPAPI in the journal when it is larger than 2,048 bytes", Detail: true),
            ],
            cancellationToken).ConfigureAwait(false);
        if (checkGitHub && gitHub is not null)
        {
            if (generation != gitHub.Generation || now != await store.StatusAsync(kind, name, cancellationToken).ConfigureAwait(false))
            {
                throw new Ag1Exception(ErrorCodes.ApprovalStale, "The GitHub connection changed while you were confirming. Review it and try again.");
            }

            char[] candidate = value.Use(static chars => chars.ToArray());
            try
            {
                await gitHub.KeepAsync(candidate, null, Contracts.Ipc.GitHubWays.Token, cancellationToken, expected: generation).ConfigureAwait(false);
                gitHub.Changed?.Invoke(Contracts.Ipc.GitHubChanges.Connected);
                return await store.StatusAsync(kind, name, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                Array.Clear(candidate);
            }
        }

        if (forMcpRegistration)
        {
            pending.Begin(name, value);
        }

        try
        {
            return await store.SetIfUnchangedAsync(kind, name, value, now, cancellationToken).ConfigureAwait(false);
        }
        catch (Ag1Exception stale) when (forMcpRegistration && stale.Code == ErrorCodes.ApprovalStale)
        {
            // Another client owns this value. Never leave a cleanup claim for it.
            pending.Committed([name]);
            throw;
        }
    }

    /// <summary>Asks, then removes the value; false, asking nothing, when none is set.</summary>
    public async Task<bool> DeleteAsync(ClientConnection from, string kind, string name, CancellationToken cancellationToken)
    {
        SecretStatus now = await store.StatusAsync(kind, name, cancellationToken).ConfigureAwait(false);
        if (now is not { Present: true, Fingerprint: { } fingerprint })
        {
            return false;
        }

        await AskAsync(
            from,
            ApprovalSubjects.SecretDelete,
            kind,
            name,
            fingerprint,
            [
                new ApprovalField("Secret", $"{kind}/{name}"),
                new ApprovalField("Fingerprint", $"{fingerprint}, the value set now"),
                new ApprovalField("Effect", "A request that needs this key fails until a new one is stored."),
            ],
            cancellationToken).ConfigureAwait(false);
        return await store.DeleteIfUnchangedAsync(kind, name, now, cancellationToken).ConfigureAwait(false);
    }

    private async Task AskAsync(ClientConnection from, string subject, string kind, string name, string fingerprint, IReadOnlyList<ApprovalField> fields, CancellationToken cancellationToken)
    {
        PolicyDocument policy = await PolicyStore.ReadAsync(reader, cancellationToken).ConfigureAwait(false);
        var action = new ControlAction(subject, StreamId.Policy, ControlDigests.Secret(subject, kind, name, fingerprint), policy.Revision, fields);
        ControlConsumption approved = await control.AskAsync(from, action, cancellationToken).ConfigureAwait(false);
        try
        {
            await control.ConsumeAloneAsync(action.Stream, approved, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failed) when (failed is Ag1Exception or OperationCanceledException)
        {
            await control.AbandonAsync(action.Stream, approved, VoidReason.OperationCancelled).ConfigureAwait(false);
            throw;
        }
    }
}
