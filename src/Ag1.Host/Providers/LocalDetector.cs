using System.Globalization;
using System.Text.Json;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;
using Ag1.Host.Providers.Catalog;
using Ag1.Providers;

namespace Ag1.Host.Providers;

/// <summary>
/// Looks for model servers on this PC (provider setup of 2026-12-03): llama.cpp, Ollama, LM Studio and vLLM at the default ports the
/// catalog names, and a program that answers one kind's paths without being it (Strata, 2026-12-10) under its own name, by read-only
/// GETs on loopback through the provider egress, each bounded by <see cref="Timeout"/>, all at once. What
/// a server says is untrusted: names are cleaned, numbers bounded, and nothing it says opens any other address. It never blocks the
/// Host's start: it runs when asked, and the Host asks in the background.
/// </summary>
internal sealed class LocalDetector(IEgressClient egress, TimeProvider time, IReadOnlyList<LocalCandidate> candidates)
{
    /// <summary>The longest one server is waited for.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);

    /// <summary>The most models kept of one server.</summary>
    public const int MaxModels = 64;

    /// <summary>The longest model file path kept; a longer one is not kept, and the model's family is then unknown.</summary>
    public const int MaxFilePath = 1024;

    /// <summary>Where it looks.</summary>
    public IReadOnlyList<LocalCandidate> Candidates { get; } = candidates;

    /// <summary>The candidates of the shipped catalog: each kind at each of its default ports on 127.0.0.1.</summary>
    public static IReadOnlyList<LocalCandidate> Defaults(CatalogLocalFile local)
    {
        ArgumentNullException.ThrowIfNull(local);
        return [.. local.Servers.SelectMany(static server => server.Ports.Select(port => new LocalCandidate(server, "http://127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture), port)))];
    }

    /// <summary>Whether <paramref name="origin"/> is one it looks at.</summary>
    public bool IsCandidate(string origin) => Candidates.Any(candidate => string.Equals(candidate.Origin, origin, StringComparison.Ordinal));

    /// <summary>Every server that answered, in the order of the candidates.</summary>
    public async Task<IReadOnlyList<FoundServer>> FindAsync(CancellationToken cancellationToken)
    {
        FoundServer?[] found = await Task.WhenAll(Candidates.Select(candidate => ProbeAsync(candidate, cancellationToken))).ConfigureAwait(false);
        return [.. found.OfType<FoundServer>()];
    }

    private async Task<FoundServer?> ProbeAsync(LocalCandidate candidate, CancellationToken cancellationToken)
    {
        CatalogLocalServer server = candidate.Server;
        using JsonDocument? listed = await GetAsync(candidate.Origin, server.Models.Path, cancellationToken).ConfigureAwait(false);
        if (listed is null)
        {
            return null;
        }

        // A one-model server (llama.cpp) may name its model by a file path; it is still found, and named "local" in requests.
        List<(string Id, string Name)> ids = [.. Elements(listed.RootElement, server.Models.List)
            .Select(element => JsonFields.Text(element, server.Models.Field))
            .Select(raw => (Id: ListingReader.Id(raw) ?? (server.PerServer && ListingReader.Name(raw) is not null ? "local" : null), Name: ListingReader.Name(raw)))
            .Where(static named => named.Id is not null && named.Name is not null)
            .Select(static named => (named.Id!, named.Name!))
            .DistinctBy(static named => named.Item1, StringComparer.Ordinal)
            .Take(server.PerServer ? 1 : MaxModels)];
        if (ids.Count == 0)
        {
            return null;
        }

        // Each path is read once, however many facts it gives (llama.cpp's /props gives the window, the levels, the template and the file).
        var read = new Dictionary<string, JsonDocument?>(StringComparer.Ordinal);
        try
        {
            async Task<JsonElement?> AtAsync(string? path)
            {
                if (path is null)
                {
                    return null;
                }

                if (!read.TryGetValue(path, out JsonDocument? document))
                {
                    document = await GetAsync(candidate.Origin, path, cancellationToken).ConfigureAwait(false);
                    read[path] = document;
                }

                return document?.RootElement;
            }

            JsonElement? context = await AtAsync(server.Context?.Path).ConfigureAwait(false);
            IReadOnlyList<string>? levels = await AtAsync(server.Levels?.Path).ConfigureAwait(false) is { } said ? JsonFields.Levels(said, server.Levels!.Field, "array") : null;
            levels = await WithOffAsync(server, levels, AtAsync).ConfigureAwait(false);

            // A program alike to the kind (Strata at llama.cpp's port, 2026-12-10) is told apart by an answer the kind is already sent;
            // only one that is alike is asked anything more.
            CatalogAlike? alike = await AlikeAsync(server, AtAsync).ConfigureAwait(false);
            if (alike?.LevelsInTemplate is { } inTemplate && levels is not { Count: > 0 })
            {
                levels = await AtAsync(inTemplate.Path).ConfigureAwait(false) is { } answer && TemplateTest.Words(JsonFields.Text(answer, inTemplate.Field), inTemplate.Member) is { Count: > 0 } words ? words : levels;
            }

            string? family = alike?.Family is { } familyAt && await AtAsync(familyAt.Path).ConfigureAwait(false) is { } health ? JsonFields.Text(health, familyAt.Field) : null;
            string? file = server.ModelFile is { } named && await AtAsync(named.Path).ConfigureAwait(false) is { } props ? JsonFields.Text(props, named.Field) : null;
            List<FoundModel> models = [.. ids.Select(id => new FoundModel(
                id.Id,
                id.Name,
                context is { } window ? Window(window, server.Context!, id.Name) : null,
                levels,
                file is { Length: > 0 and <= MaxFilePath } ? file : null,
                Family: IsFamily(family) ? family : null))];
            return new FoundServer(server, candidate.Origin, candidate.Port, models, alike?.DisplayName);
        }
        finally
        {
            foreach (JsonDocument? document in read.Values)
            {
                document?.Dispose();
            }
        }
    }

    /// <summary>
    /// The levels with the word for no reasoning first, when the server lists levels naming neither it nor <c>none</c> and its template's
    /// own effort test lists it (D-P8-94: llama.cpp never tries <c>off</c>); else the levels as they are. A server that lists no level is
    /// not asked: it takes no effort.
    /// </summary>
    private static async Task<IReadOnlyList<string>?> WithOffAsync(CatalogLocalServer server, IReadOnlyList<string>? levels, Func<string?, Task<JsonElement?>> atAsync)
    {
        if (server.OffInTemplate is not { } test || levels is not { Count: > 0 } || levels.Contains(test.Word, StringComparer.Ordinal) || levels.Contains("none", StringComparer.Ordinal))
        {
            return levels;
        }

        return await atAsync(test.Path).ConfigureAwait(false) is { } answer && TemplateTest.Lists(JsonFields.Text(answer, test.Field), test.Member, test.Word) ? [test.Word, .. levels] : levels;
    }

    /// <summary>
    /// The first program alike to <paramref name="server"/>'s kind whose test holds: the text at its member begins with its prefix,
    /// compared ordinally; null when none is, or the kind names none.
    /// </summary>
    private static async Task<CatalogAlike?> AlikeAsync(CatalogLocalServer server, Func<string?, Task<JsonElement?>> atAsync)
    {
        foreach (CatalogAlike alike in server.Alike ?? [])
        {
            if (await atAsync(alike.Is.Path).ConfigureAwait(false) is { } answer && JsonFields.Text(answer, alike.Is.Field) is { } said && said.StartsWith(alike.Is.Prefix, StringComparison.Ordinal))
            {
                return alike;
            }
        }

        return null;
    }

    /// <summary>Whether <paramref name="word"/> is fit to be a family's name: 1 to 16 lower-case ASCII letters or digits.</summary>
    private static bool IsFamily(string? word) => word is { Length: > 0 and <= 16 } && word.All(static c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c));

    private static int? Window(JsonElement root, CatalogLookup lookup, string id)
    {
        if (lookup.List is null)
        {
            return JsonFields.Number(root, lookup.Field, ProviderProfile.MinContextWindow, ProviderProfile.MaxContextWindow);
        }

        JsonElement? element = Elements(root, lookup.List).FirstOrDefault(one => lookup.Match is null || string.Equals(JsonFields.Text(one, lookup.Match), id, StringComparison.Ordinal));
        return element is { ValueKind: JsonValueKind.Object } match ? JsonFields.Number(match, lookup.Field, ProviderProfile.MinContextWindow, ProviderProfile.MaxContextWindow) : null;
    }

    private static IEnumerable<JsonElement> Elements(JsonElement root, string? list) =>
        (list is null ? root : JsonFields.Find(root, list)) is { ValueKind: JsonValueKind.Array } array ? array.EnumerateArray().Where(static element => element.ValueKind == JsonValueKind.Object) : [];

    /// <summary>One read-only GET on loopback; null for anything but a 2xx answer of JSON within the bounds.</summary>
    private async Task<JsonDocument?> GetAsync(string origin, string path, CancellationToken cancellationToken)
    {
        var request = new EgressRequest("GET", new Uri(origin + path), [new("accept", "application/json")], [], Body: null, new EgressScope([origin], Local: true));
        using var timer = new CancellationTokenSource(Timeout, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timer.Token);
        try
        {
            ListingAnswer answer = await ProviderListing.GetAsync(egress, request, time, linked.Token).ConfigureAwait(false);
            return answer is { Ok: true, Body: { } body } ? JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 32 }) : null;
        }
        catch (Exception missed) when (missed is Ag1Exception or JsonException or IOException || (missed is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return null;
        }
    }
}
