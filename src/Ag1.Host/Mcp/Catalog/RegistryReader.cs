using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Ag1.Host.Mcp.Catalog;

/// <summary>
/// Reads the MCP registry's list of servers (API <c>v0.1</c>, <c>server.json</c> of 2025-12-11 and earlier) into catalog entries (the
/// owner's request of 2026-12-03). Everything in it is untrusted: a server whose name, version or addresses are not what the registry
/// allows is left out, every text is cleaned and bounded by <see cref="CatalogText"/>, lists are bounded, and a deleted server is left
/// out. Of one name, the version the registry marks latest is kept.
/// </summary>
internal static partial class RegistryReader
{
    /// <summary>The most bytes of one server's record that are read (the registry's own bound).</summary>
    public const int MaxRecordChars = 128 * 1024;

    private const string Official = "io.modelcontextprotocol.registry/official";
    private const int MaxParts = 8;
    private const int MaxSettings = 32;
    private const int MaxVariables = 16;
    private const int MaxChoices = 32;

    /// <summary>The entries of a list's <c>servers</c>, and how many were left out.</summary>
    public static (IReadOnlyList<CatalogEntry> Entries, int Excluded) Read(JsonElement servers)
    {
        var kept = new Dictionary<string, (CatalogEntry Entry, bool Latest)>(StringComparer.OrdinalIgnoreCase);
        int excluded = 0;
        if (servers.ValueKind != JsonValueKind.Array)
        {
            return ([], 0);
        }

        foreach (JsonElement item in servers.EnumerateArray())
        {
            (CatalogEntry? entry, bool latest, bool deleted) = Entry(item);
            if (deleted)
            {
                continue;
            }

            if (entry is null)
            {
                excluded++;
                continue;
            }

            if (!kept.TryGetValue(entry.Id, out (CatalogEntry Entry, bool Latest) before) || (latest && !before.Latest)
                || (latest == before.Latest && (entry.UpdatedAt ?? DateTimeOffset.MinValue) > (before.Entry.UpdatedAt ?? DateTimeOffset.MinValue)))
            {
                kept[entry.Id] = (entry, latest);
            }
        }

        return ([.. kept.Values.Select(static pair => pair.Entry)], excluded);
    }

    /// <summary>One item of the list: the entry, or null when it is not taken; whether it is the latest; whether it was deleted.</summary>
    internal static (CatalogEntry? Entry, bool Latest, bool Deleted) Entry(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("server", out JsonElement server) || server.ValueKind != JsonValueKind.Object
            || server.GetRawText().Length > MaxRecordChars)
        {
            return (null, false, false);
        }

        JsonElement official = item.TryGetProperty("_meta", out JsonElement meta) && meta.ValueKind == JsonValueKind.Object && meta.TryGetProperty(Official, out JsonElement found) ? found : default;
        string status = CatalogText.Member(official, "status") ?? "active";
        if (string.Equals(status, "deleted", StringComparison.Ordinal))
        {
            return (null, false, true);
        }

        string? id = CatalogText.Member(server, "name");
        string? version = CatalogText.Member(server, "version");
        string? description = CatalogText.Clean(CatalogText.Member(server, "description"), CatalogText.About);
        if (id is null || !ServerName().IsMatch(id) || version is null || !IsVersion(version) || description is null)
        {
            return (null, false, false);
        }

        CatalogPackage[] packages = [.. CatalogText.Items(server, "packages", MaxParts).Select(Package).OfType<CatalogPackage>()];
        CatalogRemote[] remotes = [.. CatalogText.Items(server, "remotes", MaxParts).Select(Remote).OfType<CatalogRemote>()];
        if (packages.Length + remotes.Length == 0)
        {
            return (null, false, false);
        }

        JsonElement repository = server.TryGetProperty("repository", out JsonElement repo) ? repo : default;
        var entry = new CatalogEntry(
            id,
            CatalogText.Clean(CatalogText.Member(server, "title"), CatalogText.Short),
            description,
            version,
            CatalogText.Https(CatalogText.Member(server, "websiteUrl")),
            CatalogText.Https(CatalogText.Member(repository, "url")),
            Time(CatalogText.Member(official, "publishedAt")),
            Time(CatalogText.Member(official, "updatedAt")),
            string.Equals(status, "deprecated", StringComparison.Ordinal),
            CatalogText.Clean(CatalogText.Member(official, "statusMessage"), CatalogText.Line),
            packages,
            remotes)
        {
            Icons = [.. CatalogText.Items(server, "icons", MaxParts).Select(Icon).OfType<CatalogIcon>()],
        };
        return (entry, CatalogText.Flag(official, "isLatest"), false);
    }

    /// <summary>
    /// One icon of <c>icons</c> (D-P8-56): an absolute https address of at most 255 characters on a host name, without user information;
    /// its declared kind kept only when it is one the schema allows; its largest declared side; its theme only when light or dark.
    /// </summary>
    internal static CatalogIcon? Icon(JsonElement icon)
    {
        string? source = CatalogText.Member(icon, "src");
        if (source is null || source.Length > 255 || source.Any(static c => char.IsControl(c) || char.IsWhiteSpace(c))
            || !Uri.TryCreate(source, UriKind.Absolute, out Uri? address) || !string.Equals(address.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal)
            || address.UserInfo.Length > 0 || address.HostNameType != UriHostNameType.Dns || !address.IsDefaultPort)
        {
            return null;
        }

        string? mime = CatalogText.Member(icon, "mimeType")?.ToLowerInvariant();
        string? theme = CatalogText.Member(icon, "theme");
        int side = 0;
        foreach (JsonElement size in CatalogText.Items(icon, "sizes", MaxParts))
        {
            if (size.ValueKind == JsonValueKind.String && IconSize().Match(size.GetString()!) is { Success: true } match)
            {
                side = Math.Max(side, Math.Max(int.Parse(match.Groups["w"].ValueSpan, CultureInfo.InvariantCulture), int.Parse(match.Groups["h"].ValueSpan, CultureInfo.InvariantCulture)));
            }
        }

        return new CatalogIcon(
            address,
            mime is "image/png" or "image/jpeg" or "image/jpg" or "image/svg+xml" or "image/webp" or "image/x-icon" or "image/vnd.microsoft.icon" ? mime : null,
            side,
            theme is "light" or "dark" ? theme : null);
    }

    private static CatalogPackage? Package(JsonElement package)
    {
        string? type = CatalogText.Member(package, "registryType");
        string? identifier = CatalogText.Member(package, "identifier");
        string transport = CatalogText.Member(package.TryGetProperty("transport", out JsonElement wire) ? wire : default, "type") ?? "stdio";
        if (type is null || !Word().IsMatch(type) || identifier is null || identifier.Length > 512 || identifier.Any(static c => char.IsControl(c) || char.IsWhiteSpace(c)))
        {
            return null;
        }

        string? version = CatalogText.Member(package, "version");
        string? sha = CatalogText.Member(package, "fileSha256");
        return new CatalogPackage(
            type.ToLowerInvariant(),
            identifier,
            version is not null && version.Length <= 128 && !version.Any(char.IsWhiteSpace) ? version : null,
            CatalogText.Member(package, "runtimeHint") is { } hint && Word().IsMatch(hint) ? hint : null,
            Word().IsMatch(transport) ? transport : "stdio",
            sha is not null && Sha().IsMatch(sha) ? sha : null,
            [.. CatalogText.Items(package, "runtimeArguments", MaxSettings).Select(Argument).OfType<CatalogArgument>()],
            [.. CatalogText.Items(package, "packageArguments", MaxSettings).Select(Argument).OfType<CatalogArgument>()],
            [.. CatalogText.Items(package, "environmentVariables", MaxSettings).Select(variable => Setting(variable, "variable", EnvironmentName())).OfType<CatalogSetting>()]);
    }

    private static CatalogRemote? Remote(JsonElement remote)
    {
        string? type = CatalogText.Member(remote, "type");
        string? url = CatalogText.Member(remote, "url");
        if (type is null || !Word().IsMatch(type) || url is null || url.Length > 512 || !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || url.Any(static c => char.IsControl(c) || char.IsWhiteSpace(c)))
        {
            return null;
        }

        IReadOnlyList<CatalogInput> address = Inputs(remote, "address", secret: false, Placeholders(url));
        CatalogSetting[] headers = [.. CatalogText.Items(remote, "headers", MaxSettings).Select(header => Setting(header, "header", HeaderName())).OfType<CatalogSetting>()];
        return new CatalogRemote(type, url, headers, address);
    }

    /// <summary>A header or a variable, its template's parts as inputs, or itself when it has no value.</summary>
    private static CatalogSetting? Setting(JsonElement setting, string kind, Regex names)
    {
        string? name = CatalogText.Member(setting, "name");
        if (name is null || !names.IsMatch(name))
        {
            return null;
        }

        string? value = CatalogText.Member(setting, "value");
        bool secret = CatalogText.Flag(setting, "isSecret");
        if (value is not null && (value.Length > CatalogTemplate.MaxValue || value.Any(char.IsControl)))
        {
            return null;
        }

        IReadOnlyList<CatalogInput> inputs = value is null
            ? [Input(setting, name, kind, secret)]
            : Inputs(setting, kind, secret, Placeholders(value));
        return new CatalogSetting(name, value, secret, inputs);
    }

    private static CatalogArgument? Argument(JsonElement argument)
    {
        bool named = string.Equals(CatalogText.Member(argument, "type"), "named", StringComparison.Ordinal);
        string? name = CatalogText.Member(argument, "name");
        string? value = CatalogText.Member(argument, "value");
        if ((named && (name is null || name.Length > 64 || !name.StartsWith('-') || name.Any(char.IsWhiteSpace))) || (value?.Length > CatalogTemplate.MaxValue) || (value?.Any(char.IsControl) ?? false))
        {
            return null;
        }

        string label = name?.TrimStart('-') is { Length: > 0 } flag ? flag : CatalogText.Clean(CatalogText.Member(argument, "valueHint"), 64) ?? "argument";
        bool secret = CatalogText.Flag(argument, "isSecret");
        IReadOnlyList<CatalogInput> inputs = value is null
            ? [Input(argument, VariableName().IsMatch(label) ? label : "argument", "argument", secret)]
            : Inputs(argument, "argument", secret, Placeholders(value));
        return new CatalogArgument(named, named ? name : null, value, inputs);
    }

    /// <summary>The inputs of a template's <c>{name}</c> parts, from the variables declared for them, or plain when not declared.</summary>
    private static IReadOnlyList<CatalogInput> Inputs(JsonElement owner, string kind, bool secret, IReadOnlyList<string> placeholders)
    {
        JsonElement declared = owner.TryGetProperty("variables", out JsonElement variables) && variables.ValueKind == JsonValueKind.Object ? variables : default;
        return [.. placeholders.Take(MaxVariables).Select(name => declared.ValueKind == JsonValueKind.Object && declared.TryGetProperty(name, out JsonElement variable)
            ? Input(variable, name, kind, secret || CatalogText.Flag(variable, "isSecret"))
            : new CatalogInput(name, kind, null, Required: true, secret, null, null))];
    }

    private static CatalogInput Input(JsonElement input, string name, string kind, bool secret)
    {
        string[] choices = [.. CatalogText.Items(input, "choices", MaxChoices).Where(static choice => choice.ValueKind == JsonValueKind.String)
            .Select(static choice => choice.GetString()!).Where(static choice => choice.Length <= 256 && !choice.Any(char.IsControl))];
        string? fallback = CatalogText.Member(input, "default");
        return new CatalogInput(
            name,
            kind,
            CatalogText.Clean(CatalogText.Member(input, "description"), CatalogText.Line),
            CatalogText.Flag(input, "isRequired"),
            secret,
            secret || fallback is null || fallback.Length > 1024 || fallback.Any(char.IsControl) ? null : fallback,
            choices.Length == 0 ? null : choices);
    }

    /// <summary>The <c>{name}</c> parts of a template, in order, each once.</summary>
    private static IReadOnlyList<string> Placeholders(string template) =>
        [.. Placeholder().Matches(template).Select(static match => match.Groups["name"].Value).Distinct(StringComparer.Ordinal)];

    private static DateTimeOffset? Time(string? text) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset when) ? when : null;

    private static bool IsVersion(string version) => version.Length is > 0 and <= 64 && version.All(static c => c is > ' ' and <= '~');

    [GeneratedRegex(@"\A[a-zA-Z0-9.-]{1,120}/[a-zA-Z0-9._-]{1,120}\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex ServerName();

    [GeneratedRegex(@"\A[a-z][a-z0-9.+-]{0,31}\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Word();

    [GeneratedRegex(@"\A[a-f0-9]{64}\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Sha();

    [GeneratedRegex(@"\A[A-Za-z_][A-Za-z0-9_]{0,63}\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex EnvironmentName();

    [GeneratedRegex(@"\A[!#$%&'*+.^_`|~0-9A-Za-z-]{1,64}\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex HeaderName();

    [GeneratedRegex(@"\A[A-Za-z0-9_.-]{1,64}\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex VariableName();

    [GeneratedRegex(@"\A(?<w>[0-9]{1,4})x(?<h>[0-9]{1,4})\z", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex IconSize();

    [GeneratedRegex(@"\{(?<name>[A-Za-z0-9_.-]{1,64})\}", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Placeholder();
}
