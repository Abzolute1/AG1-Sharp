using System.Security.Cryptography;
using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Domain.Errors;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>Stores fresh secret references before registering an MCP server. Cleanup never touches an uncertain registration.</summary>
internal sealed class McpRegistration(ISettingsCalls calls, IUiDispatcher ui)
{
    public async Task<McpServerBody?> AddAsync(McpAddForm form, IReadOnlyList<string> values, CancellationToken cancellationToken)
    {
        // A retry or a second client must never overwrite a key used by a working server.
        var fields = form.Named();
        var references = fields.ToDictionary(static pair => pair.Field, pair => FreshReference(form.Reference(pair.Field)));
        McpRegisterBody body = form.Body(references);
        var attempted = new List<string>();
        bool registering = false;
        ui.Post(() => (form.IsBusy, form.Problem) = (true, string.Empty));
        McpServerBody added;
        try
        {
            foreach ((McpSecretField field, int index) in fields)
            {
                byte[] bytes = Encoding.UTF8.GetBytes(values[index].Trim());
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    // A lost reply does not prove that the write failed. Until registration
                    // starts no live server can depend on any of these fresh references.
                    attempted.Add(references[field]);
                    _ = await calls.CallAsync<SecretSetBody, SecretStatusBody>(UiMethods.SecretSet, new SecretSetBody("provider", references[field], bytes) { ForMcpRegistration = true }, cancellationToken).ConfigureAwait(false);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(bytes);
                }
            }

            registering = true;
            added = await calls.CallAsync<McpRegisterBody, McpServerBody>(UiMethods.McpAdd, body, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failed) when (failed is HostCallException or IOException or ObjectDisposedException or OperationCanceledException)
        {
            string feedback = await ExplainFailedAddAsync(failed, registering, attempted).ConfigureAwait(false);
            ui.Post(() => (form.IsBusy, form.Problem) = (false, feedback));
            if (failed is OperationCanceledException)
            {
                throw;
            }

            return null;
        }

        return added;
    }

    private static string FreshReference(string name)
    {
        string suffix = "." + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        return name[..Math.Min(name.Length, Domain.Secrets.SecretNames.MaxName - suffix.Length)] + suffix;
    }

    private async Task<string> ExplainFailedAddAsync(Exception failed, bool registering, List<string> attempted)
    {
        string detail = failed is HostCallException host ? SettingsPageModel.Plain(host) : "The request was interrupted.";
        if (registering && (failed is not HostCallException refused || (attempted.Count > 0 && !RefusedRegistration(refused.Code))))
        {
            // A lost reply can follow a committed registration. Never remove keys a live server might need.
            string names = string.Join(", ", attempted);
            return "Could not confirm the result. Refresh Servers before retrying. " + detail
                + (names.Length == 0 ? string.Empty : " Check these vault entries: " + names);
        }

        var remaining = new List<string>();
        if (!registering && attempted.Count > 0 && failed is HostCallException rejected && RefusedRegistration(rejected.Code))
        {
            // The owner declined the latest write before it could commit.
            attempted.RemoveAt(attempted.Count - 1);
        }

        foreach (string reference in attempted)
        {
            try
            {
                SecretStatusBody status = await calls.CallAsync<SecretRefBody, SecretStatusBody>(UiMethods.SecretDelete, new SecretRefBody("provider", reference), CancellationToken.None).ConfigureAwait(false);
                if (status.Present)
                {
                    remaining.Add(reference);
                }
            }
            catch (Exception cleanup) when (cleanup is HostCallException or IOException or ObjectDisposedException or OperationCanceledException)
            {
                remaining.Add(reference);
            }
        }

        return remaining.Count == 0 ? "Nothing was added. " + detail
            : "Server was not added. " + detail + " Check these vault entries: " + string.Join(", ", remaining);
    }

    private static bool RefusedRegistration(string code) =>
        string.Equals(code, ErrorCodes.McpRegistrationInvalid.Value, StringComparison.Ordinal)
        || string.Equals(code, ErrorCodes.ActionDenied.Value, StringComparison.Ordinal)
        || string.Equals(code, ErrorCodes.ApprovalExpired.Value, StringComparison.Ordinal)
        || string.Equals(code, ErrorCodes.ApprovalStale.Value, StringComparison.Ordinal);
}
