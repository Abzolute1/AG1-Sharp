using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Tools;
using Ag1.Tools.Arguments;

namespace Ag1.Host.Web;

/// <summary>
/// The user's web search choices (2026-12-03), kept in <c>web-search.json</c> in the data folder: the search (<c>auto</c> until the
/// user picks another), the region of results (none until picked) and where sites' icons come from (the sites themselves until the
/// user picks DuckDuckGo's icon service or none). Each <c>web_search</c> call is sent the search and the region by the Host
/// (<see cref="Added"/>). Written whole and moved into place; a file that cannot be read is as if nothing had been chosen. Thread-safe.
/// </summary>
internal sealed class WebSettings
{
    /// <summary>The regions offered, as DuckDuckGo names them, with their names; the first is none.</summary>
    public static readonly IReadOnlyList<WebRegionBody> Regions =
    [
        new(string.Empty, "Any region"), new("us-en", "United States (English)"), new("uk-en", "United Kingdom (English)"), new("ca-en", "Canada (English)"),
        new("au-en", "Australia (English)"), new("in-en", "India (English)"), new("no-no", "Norway (Norwegian)"), new("se-sv", "Sweden (Swedish)"),
        new("dk-da", "Denmark (Danish)"), new("fi-fi", "Finland (Finnish)"), new("de-de", "Germany (German)"), new("fr-fr", "France (French)"),
        new("es-es", "Spain (Spanish)"), new("it-it", "Italy (Italian)"), new("nl-nl", "Netherlands (Dutch)"), new("pl-pl", "Poland (Polish)"),
        new("br-pt", "Brazil (Portuguese)"), new("mx-es", "Mexico (Spanish)"), new("jp-jp", "Japan (Japanese)"), new("kr-kr", "Korea (Korean)"),
        new("cn-zh", "China (Chinese)"), new("tw-tzh", "Taiwan (Chinese)"),
    ];

    private readonly Lock _gate = new();
    private readonly string? _path;
    private readonly ISecretStore? _secrets;
    private WebSettingsFile? _file;

    /// <summary>Choices kept in <paramref name="dataDirectory"/> (in memory only when it is null); <paramref name="secrets"/> says whether a Brave or Tavily key is kept.</summary>
    public WebSettings(string? dataDirectory, ISecretStore? secrets)
    {
        _path = dataDirectory is null ? null : Path.Combine(dataDirectory, "web-search.json");
        _secrets = secrets;
    }

    /// <summary>Where icons come from now.</summary>
    public string Icons
    {
        get
        {
            lock (_gate)
            {
                return File().Icons ?? WebIconSources.Site;
            }
        }
    }

    /// <summary>The choices, and whether a Brave key and a Tavily key are kept.</summary>
    public async Task<WebSettingsBody> ReadAsync(CancellationToken cancellationToken)
    {
        bool brave = await KeptAsync(WebSearchProviders.BraveSecretRef, cancellationToken).ConfigureAwait(false);
        bool tavily = await KeptAsync(WebSearchProviders.TavilySecretRef, cancellationToken).ConfigureAwait(false);
        lock (_gate)
        {
            WebSettingsFile file = File();
            return new WebSettingsBody(file.Provider ?? WebSearchProviders.Auto, file.Region ?? string.Empty, file.Icons ?? WebIconSources.Site, brave, WebSearchProviders.All, Regions, tavily);
        }
    }

    /// <summary>Changes what is given; what is null stays.</summary>
    /// <exception cref="MalformedValueException">A value is not one that can be chosen.</exception>
    public Task<WebSettingsBody> SetAsync(WebSettingsSetBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        Require(body.Provider is null || WebSearchProviders.All.Contains(body.Provider, StringComparer.Ordinal), "The search is one of " + string.Join(", ", WebSearchProviders.All) + ".");
        Require(body.Region is null || Regions.Any(region => string.Equals(region.Value, body.Region, StringComparison.Ordinal)), "The region is one of those web.settings.get lists.");
        Require(body.Icons is null or WebIconSources.Site or WebIconSources.Service or WebIconSources.None, "Icons come from site, service or none.");
        lock (_gate)
        {
            WebSettingsFile file = File();
            Write(file with
            {
                Provider = body.Provider is null ? file.Provider : body.Provider is WebSearchProviders.Auto ? null : body.Provider,
                Region = body.Region is null ? file.Region : body.Region.Length == 0 ? null : body.Region,
                Icons = body.Icons is null ? file.Icons : body.Icons is WebIconSources.Site ? null : body.Icons,
            });
        }

        return ReadAsync(cancellationToken);
    }

    /// <summary>What the Host adds to a call of <paramref name="tool"/>: for <c>web_search</c>, the search and the region chosen.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Added(string tool)
    {
        if (!string.Equals(tool, ToolNames.WebSearch, StringComparison.Ordinal))
        {
            return [];
        }

        lock (_gate)
        {
            WebSettingsFile file = File();
            List<KeyValuePair<string, string>> added = [];
            if (file.Provider is { } provider)
            {
                added.Add(new("provider", provider));
            }

            if (file.Region is { } region)
            {
                added.Add(new("region", region));
            }

            return added;
        }
    }

    private static void Require(bool holds, string message)
    {
        if (!holds)
        {
            throw new MalformedValueException(ErrorCodes.TextMalformed, message);
        }
    }

    private async Task<bool> KeptAsync(string name, CancellationToken cancellationToken) =>
        _secrets is not null && (await _secrets.StatusAsync(Domain.Secrets.SecretNames.ProviderKind, name, cancellationToken).ConfigureAwait(false)).Present;

    private WebSettingsFile File()
    {
        if (_file is { } known)
        {
            return known;
        }

        _file = new WebSettingsFile(WebSettingsFile.CurrentVersion);
        if (_path is null || !System.IO.File.Exists(_path))
        {
            return _file;
        }

        try
        {
            if (JsonSerializer.Deserialize(System.IO.File.ReadAllBytes(_path), WebSettingsJsonContext.Default.WebSettingsFile) is { Version: WebSettingsFile.CurrentVersion } read)
            {
                _file = read;
            }
        }
        catch (Exception unreadable) when (unreadable is JsonException or IOException or UnauthorizedAccessException)
        {
            // What cannot be read is as if nothing had been chosen; the next change writes it again.
        }

        return _file;
    }

    private void Write(WebSettingsFile file)
    {
        if (_path is not null)
        {
            string temporary = _path + ".new";
            System.IO.File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(file, WebSettingsJsonContext.Default.WebSettingsFile));
            System.IO.File.Move(temporary, _path, overwrite: true);
        }

        _file = file;
    }
}
