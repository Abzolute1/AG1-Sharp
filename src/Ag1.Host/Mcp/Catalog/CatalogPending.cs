using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Secrets;
using Ag1.Host.Providers;
using Ag1.Mcp.Trust;

namespace Ag1.Host.Mcp.Catalog;

/// <summary>
/// An MCP registration and the Windows vault cannot commit together. Before writing each new key,
/// remember a keyed proof of its random name and exact value. On an uncertain result, consult the
/// durable definitions, including disabled servers, before removing anything. Never infer ownership
/// from a prefix, and never put a credential or a reusable vault fingerprint in these files.
/// </summary>
internal sealed class CatalogPending(
    string directory,
    byte[] installationKey,
    ISecretStore secrets,
    ISecretVault vault,
    Func<CancellationToken, Task<IReadOnlyList<McpServerDefinition>>> servers)
{
    private static readonly SearchValues<char> Hex = SearchValues.Create("0123456789abcdef");
    private const string Extension = ".pending";
    private readonly byte[] _key = HMACSHA256.HashData(installationKey, "AG1 Sharp MCP pending key v1"u8);
    private string Folder => Path.Combine(directory, "mcp-pending");

    public void Begin(string reference, SecretValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Directory.CreateDirectory(Folder);
        string path = Receipt(reference);
        // Only a complete, flushed receipt may precede the vault write. If the process
        // stops during staging, the next run discards that file without touching the vault.
        string staging = path + ".new";
        var file = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (file)
            {
                file.Write(Proof(reference, value));
                file.Flush(flushToDisk: true);
            }

            File.Move(staging, path, overwrite: false);
        }
        catch
        {
            DiscardStaging(staging);
            throw;
        }
    }

    /// <summary>If removing a receipt fails after commit, the next startup will see the saved claim.</summary>
    public void Committed(IReadOnlyList<string> references)
    {
        ArgumentNullException.ThrowIfNull(references);
        foreach (string reference in references)
        {
            try
            {
                File.Delete(Receipt(reference));
            }
            catch (Exception failed) when (failed is IOException or UnauthorizedAccessException)
            {
                // This is only a receipt. Its presence cannot undo a recorded registration.
            }
        }
    }

    /// <summary>Called once before accepting connections, and only with a healthy writable journal.</summary>
    public async Task<bool> RecoverAsync(CancellationToken cancellationToken)
    {
        if (!Directory.Exists(Folder))
        {
            return true;
        }

        try
        {
            RequireFolder();
            foreach (string staging in Directory.EnumerateFiles(Folder, "*" + Extension + ".new"))
            {
                cancellationToken.ThrowIfCancellationRequested();
                string reference = Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(staging));
                if (Valid(reference) && string.Equals(Receipt(reference) + ".new", staging, StringComparison.Ordinal))
                {
                    DiscardStaging(staging);
                }
            }

            string[] pending = [.. Directory.EnumerateFiles(Folder, "*" + Extension).Select(static path => Path.GetFileNameWithoutExtension(path))];
            await ReconcileAsync(pending, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (Exception failed) when (failed is Ag1Exception or IOException or UnauthorizedAccessException)
        {
            // Preserve evidence on a transient read or deletion failure. Startup can still proceed.
            return false;
        }
    }

    /// <summary>Read the claims even if the original request was cancelled after journal commit.</summary>
    public async Task ReconcileAsync(IReadOnlyList<string> pending, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pending);
        if (pending.Count == 0)
        {
            return;
        }

        var claimed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (McpServerDefinition definition in await servers(cancellationToken).ConfigureAwait(false))
        {
            claimed.UnionWith(definition switch
            {
                McpHttpDefinition http => http.Headers.Select(static header => header.SecretRef),
                McpStdioDefinition stdio => stdio.Variables.Values,
                _ => throw new IOException("An MCP registration could not be checked."),
            });
        }

        var profiles = new ModelStore(directory).Profiles();
        if (profiles.Problem is not null)
        {
            throw new IOException("AG1 could not check the saved model connections.");
        }

        claimed.UnionWith(profiles.Profiles.Select(static profile => profile.SecretRef).OfType<string>());
        Exception? first = null;
        foreach (string reference in pending)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                string path = Receipt(reference);
                if (!claimed.Contains(reference))
                {
                    await RemoveOwnedAsync(path, reference, cancellationToken).ConfigureAwait(false);
                }

                File.Delete(path);
            }
            catch (Exception failed) when (failed is Ag1Exception or IOException or UnauthorizedAccessException)
            {
                first ??= failed;
            }
        }

        if (first is not null)
        {
            throw new Ag1Exception(ErrorCodes.VaultFailed, "MCP setup stopped. The vault could not confirm removal of every temporary credential.", first);
        }
    }

    private async Task RemoveOwnedAsync(string path, string reference, CancellationToken cancellationToken)
    {
        var receipt = new FileInfo(path);
        if ((receipt.Attributes & FileAttributes.ReparsePoint) == FileAttributes.ReparsePoint || receipt.Length != SHA256.HashSizeInBytes)
        {
            throw new IOException("An MCP setup receipt is incomplete.");
        }

        byte[] proof = new byte[SHA256.HashSizeInBytes];
        using (FileStream stream = receipt.OpenRead())
        {
            stream.ReadExactly(proof);
        }

        using SecretValue? current = await vault.TryGetAsync(reference, cancellationToken).ConfigureAwait(false);
        if (current is not null && CryptographicOperations.FixedTimeEquals(proof, Proof(reference, current)))
        {
            _ = await secrets.DeleteAsync(SecretNames.ProviderKind, reference, cancellationToken).ConfigureAwait(false);
        }
    }

    private byte[] Proof(string reference, SecretValue value) => value.Use(chars =>
    {
        using var mac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, _key);
        mac.AppendData(Encoding.UTF8.GetBytes(reference + "\0"));
        byte[] bytes = new byte[Encoding.UTF8.GetByteCount(chars)];
        try
        {
            _ = Encoding.UTF8.GetBytes(chars, bytes);
            mac.AppendData(bytes);
            return mac.GetHashAndReset();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    });

    private static void DiscardStaging(string staging)
    {
        try
        {
            if (!File.GetAttributes(staging).HasFlag(FileAttributes.ReparsePoint))
            {
                File.Delete(staging);
            }
        }
        catch (Exception failed) when (failed is IOException or UnauthorizedAccessException)
        {
            // The staging file has no authority. A later startup can try again.
        }
    }

    /// <summary>Names assigned by the manual Add server form. A name alone never grants permission to delete.</summary>
    internal static bool IsManual(string reference) => Fresh(reference, "mcp.", '.');

    /// <summary>The journal now owns these references. A lost reply after this point cannot orphan the keys.</summary>
    public void ManualRegistrationSaved(McpServerDefinition definition)
    {
        IEnumerable<string> references = definition switch
        {
            McpHttpDefinition http => http.Headers.Select(static header => header.SecretRef),
            McpStdioDefinition stdio => stdio.Variables.Values,
            _ => [],
        };
        Committed([.. references.Where(IsManual)]);
    }

    private static bool Valid(string reference) => Fresh(reference, "mcp-", '-') || IsManual(reference);

    private static bool Fresh(string reference, string prefix, char separator) =>
        SecretNames.Refusal(SecretNames.ProviderKind, reference) is null &&
        reference.StartsWith(prefix, StringComparison.Ordinal) && reference.Length > 37 &&
        reference[^33] == separator && !reference.AsSpan(^32).ContainsAnyExcept(Hex);

    private string Receipt(string reference)
    {
        if (!Valid(reference))
        {
            throw new IOException("An MCP setup receipt has an invalid name.");
        }

        RequireFolder();
        return Path.Combine(Folder, reference + Extension);
    }

    private void RequireFolder()
    {
        if ((File.GetAttributes(Folder) & FileAttributes.ReparsePoint) == FileAttributes.ReparsePoint)
        {
            throw new IOException("The MCP setup folder must not be a link.");
        }
    }
}
