using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Secrets;
using Ag1.Mcp;
using Ag1.Mcp.Trust;

namespace Ag1.Host.Mcp.Catalog;

/// <summary>
/// Turns a reviewed catalog entry into a configured server (the owner's request of 2026-12-03), through <c>mcp.add</c>'s own path, so
/// that its checks, its question to the owner and its handling of keys apply: an address with its headers, their values kept in the
/// vault; a package installed first (no code of it runs while it is installed) and registered to run in the access chosen. A key stored
/// for a server the owner then refused is removed again. Nothing here starts the server; the caller tests it once it is added.
/// </summary>
internal sealed class CatalogAdder(ISecretStore secrets, PackageInstaller installer)
{
    /// <summary>The kind of secret the vault keeps a server's keys under: the kind its references name.</summary>
    private const string Kind = SecretNames.ProviderKind;

    /// <summary>What adding an entry asks of <c>mcp.add</c>, with the keys it stored for it and where its package went.</summary>
    /// <exception cref="McpException">The way chosen cannot be added, an input is missing, or the package could not be installed.</exception>
    public async Task<CatalogRegistration> PrepareAsync(CatalogEntry entry, CatalogOption option, string name, string? access, IReadOnlyDictionary<string, string> values, PackageFacts facts, WorkspaceId workspace, McpServerDefinition? before, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(option);
        if (!option.Body.Supported)
        {
            throw Invalid(option.Body.Unsupported ?? "This way to connect cannot be added.");
        }

        var stored = new List<string>();
        try
        {
            if (option.Remote is { } remote)
            {
                string address = CatalogTemplate.Render(remote.Url, remote.AddressInputs, values, "The address") ?? throw Invalid("The address needs every one of its parts.");
                var headers = new List<McpHeaderBody>();
                foreach (CatalogSetting header in remote.Headers)
                {
                    string reference = Reference(name, header.Name);
                    if (header.Render(values) is { } value)
                    {
                        await StoreAsync(reference, value, stored, cancellationToken).ConfigureAwait(false);
                        headers.Add(new McpHeaderBody(header.Name, reference));
                    }
                    else if (before is McpHttpDefinition kept && string.Equals(kept.Endpoint.AbsoluteUri, new Uri(address).AbsoluteUri, StringComparison.Ordinal)
                        && kept.Headers.FirstOrDefault(old => string.Equals(old.Name, header.Name, StringComparison.OrdinalIgnoreCase)) is { } previous)
                    {
                        // An unchanged endpoint may retain its previous reference, including legacy ones.
                        headers.Add(new McpHeaderBody(header.Name, previous.SecretRef, previous.Prefix));
                    }
                }

                return new CatalogRegistration(new McpRegisterBody(Http: new McpHttpBody(name, address, headers)), null, stored);
            }

            return await PackageAsync(entry, option, name, access, values, facts, workspace, before as McpStdioDefinition, stored, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await ForgetAsync(stored).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Removes the keys stored for a server that was not added after all.</summary>
    public async Task ForgetAsync(IReadOnlyList<string> stored)
    {
        ArgumentNullException.ThrowIfNull(stored);
        Exception? first = null;
        foreach (string reference in stored)
        {
            try
            {
                _ = await secrets.DeleteAsync(Kind, reference, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception failure) when (failure is Ag1Exception or IOException or UnauthorizedAccessException or OperationCanceledException)
            {
                first ??= failure;
            }
        }

        if (first is not null)
        {
            throw new Ag1Exception(ErrorCodes.VaultFailed, "MCP setup stopped. The vault could not confirm removal of every temporary credential.", first);
        }
    }

    /// <summary>The access a package runs in: the one asked for, which must be offered, or the one recommended.</summary>
    public static string AccessOf(CatalogOption option, string? asked)
    {
        ArgumentNullException.ThrowIfNull(option);
        McpCatalogAccessBody? chosen = asked is null
            ? option.Body.Access.FirstOrDefault(static access => access.Recommended)
            : option.Body.Access.FirstOrDefault(access => string.Equals(access.Id, asked, StringComparison.Ordinal));
        return chosen switch
        {
            null when asked is null => throw Invalid("This package cannot run on this PC yet: " + string.Join(" ", option.Body.Access.Where(static access => access.Why is not null).Select(static access => access.Why).Distinct(StringComparer.Ordinal))),
            null => throw Invalid($"'{asked}' is not a way this package runs: choose {McpCatalogAccess.Contained} or {McpCatalogAccess.Full}."),
            { Available: false } => throw Invalid(chosen.Why ?? "That access cannot be chosen for this package."),
            _ => chosen.Id,
        };
    }

    private async Task<CatalogRegistration> PackageAsync(CatalogEntry entry, CatalogOption option, string name, string? access, IReadOnlyDictionary<string, string> values, PackageFacts facts, WorkspaceId workspace, McpStdioDefinition? before, List<string> stored, CancellationToken cancellationToken)
    {
        CatalogPackage package = option.Package!;
        string chosen = AccessOf(option, access);
        PackagePlan plan = PackagePlan.Of(package);
        var variables = new Dictionary<string, string>(StringComparer.Ordinal);
        var plain = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (CatalogSetting setting in package.Environment)
        {
            string reference = Reference(name, setting.Name);
            string? value = setting.Render(values);
            if (value is null)
            {
                // An update given no new value keeps what the server had.
                if (before?.Variables.TryGetValue(setting.Name, out string? held) == true)
                {
                    variables[setting.Name] = held;
                }
                else if (before?.Environment?.TryGetValue(setting.Name, out string? kept) == true)
                {
                    plain[setting.Name] = kept;
                }

                continue;
            }

            if (setting.Secret)
            {
                await StoreAsync(reference, value, stored, cancellationToken).ConfigureAwait(false);
                variables[setting.Name] = reference;
            }
            else
            {
                plain[setting.Name] = value;
            }
        }

        // A key is never put on a command line, where the registration (and so the journal) and the process list would show it:
        // Docker's -e NAME=value with a key becomes -e NAME, its value from the vault; any other argument with a key is refused.
        var runtime = new List<CatalogArgument>();
        foreach (CatalogArgument argument in package.RuntimeArguments)
        {
            runtime.Add(await KeylessAsync(argument, plan, name, values, variables, stored, cancellationToken).ConfigureAwait(false));
        }

        if (package.PackageArguments.Any(argument => argument.Inputs.Any(input => input.Secret && values.ContainsKey(input.Name))))
        {
            throw Invalid(OnCommandLine);
        }

        IReadOnlyList<string> passed = [.. variables.Keys.Concat(plain.Keys).Order(StringComparer.Ordinal)];
        InstalledProgram program = await installer.InstallAsync(entry, package with { RuntimeArguments = runtime }, plan, facts, workspace, string.Equals(chosen, McpCatalogAccess.Contained, StringComparison.Ordinal), values, passed, cancellationToken).ConfigureAwait(false);
        string tier = string.Equals(chosen, McpCatalogAccess.Full, StringComparison.Ordinal) ? "T4" : "T2";
        var body = new McpStdioBody(name, program.Executable, program.Arguments, variables, tier, Lifecycle: null, plain.Count == 0 ? null : plain);
        return new CatalogRegistration(new McpRegisterBody(Stdio: body), program.Folder, stored) { Access = chosen };
    }

    /// <summary>Why a package that wants a key on its command line is not added.</summary>
    private const string OnCommandLine = "This package wants a key on its command line, where it could be seen by other programs and is kept with the server's settings; AG1 Sharp does not put keys there. Choose another way if it has one.";

    /// <summary>
    /// <paramref name="argument"/> as it may be passed: as it is when it holds no key given; Docker's <c>-e NAME=value</c> with a key as
    /// <c>-e NAME</c>, the value kept in the vault and given to Docker in its environment.
    /// </summary>
    private async Task<CatalogArgument> KeylessAsync(CatalogArgument argument, PackagePlan plan, string name, IReadOnlyDictionary<string, string> values, Dictionary<string, string> variables, List<string> stored, CancellationToken cancellationToken)
    {
        if (!argument.Inputs.Any(input => input.Secret && values.ContainsKey(input.Name)))
        {
            return argument;
        }

        int equals = argument.Value?.IndexOf('=', StringComparison.Ordinal) ?? -1;
        string? variable = equals > 0 ? argument.Value![..equals] : null;
        if (plan.Kind != PackageKind.Docker || argument.Name is not ("-e" or "--env") || variable is null || !variable.All(static c => char.IsAsciiLetterOrDigit(c) || c == '_') || char.IsAsciiDigit(variable[0]))
        {
            throw Invalid(OnCommandLine);
        }

        string? value = CatalogTemplate.Render(argument.Value![(equals + 1)..], argument.Inputs, values, variable);
        if (value is null)
        {
            return argument with { Inputs = [], Value = null, Named = false, Name = null };
        }

        string reference = Reference(name, variable);
        await StoreAsync(reference, value, stored, cancellationToken).ConfigureAwait(false);
        variables[variable] = reference;
        return new CatalogArgument(true, argument.Name, variable, []);
    }

    private async Task StoreAsync(string reference, string value, List<string> stored, CancellationToken cancellationToken)
    {
        char[] chars = value.ToCharArray();
        try
        {
            using var secret = new SecretValue(chars);
            // Each attempt owns a fresh random reference. A vault can persist it and then
            // lose the acknowledgement, including when the caller cancels mid-write.
            stored.Add(reference);
            _ = await secrets.SetAsync(Kind, reference, secret, cancellationToken).ConfigureAwait(false);
        }
        catch (Ag1Exception refused) when (refused.Code == ErrorCodes.SecretInvalid)
        {
            throw Invalid($"The value given for {reference} cannot be kept in the vault: {refused.Message}");
        }
        finally
        {
            Array.Clear(chars);
        }
    }

    /// <summary>The vault's name for a server's header or variable: <c>mcp-&lt;server&gt;-&lt;name&gt;</c> in the letters a reference takes.</summary>
    public static string Reference(string server, string setting)
    {
        ArgumentNullException.ThrowIfNull(setting);
        var reference = new StringBuilder("mcp-").Append(server).Append('-');
        foreach (char c in setting.ToLowerInvariant())
        {
            reference.Append(char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' ? c : '-');
        }

        // Rollback must own every name it deletes, including on retries and concurrent updates.
        string suffix = "-" + Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
        return reference.ToString(0, Math.Min(reference.Length, SecretNames.MaxName - suffix.Length)) + suffix;
    }

    /// <summary>
    /// The configured server's name for an entry: the last part of its registry name, in the letters a name takes, at most 32, starting
    /// with a letter; with a number after it when <paramref name="taken"/> says that name is used by another.
    /// </summary>
    public static string NameFor(CatalogEntry entry, Func<string, bool> taken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(taken);
        string last = entry.Id[(entry.Id.IndexOf('/', StringComparison.Ordinal) + 1)..].ToLowerInvariant();
        string cleaned = new([.. last.Select(static c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '_' or '-' ? c : '-')]);
        cleaned = cleaned.TrimStart('-', '_', '0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
        string stem = cleaned.Length == 0 ? "server" : cleaned.Length > 28 ? cleaned[..28].TrimEnd('-', '_') : cleaned;
        string name = stem;
        for (int suffix = 2; taken(name) && suffix < 100; suffix++)
        {
            name = stem + "-" + suffix.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        return name;
    }

    private static McpException Invalid(string why) => new(ErrorCodes.McpRegistrationInvalid, why);
}
