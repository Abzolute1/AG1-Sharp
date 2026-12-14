using System.Text.Json;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;

namespace Ag1.Host.LocalModels.Sources;

/// <summary>
/// llama.cpp's releases, from the official repository only (<c>ggml-org/llama.cpp</c> on GitHub): the tested build this release of
/// AG1 Sharp pins with its checksums (<c>LlamaReleases.json</c>, shipped), or, when the owner asks for it, the newest build GitHub lists,
/// read from GitHub's API without an account. Its files are fetched from <c>github.com</c>, which sends them on to
/// <c>release-assets.githubusercontent.com</c>; no other host is followed.
/// </summary>
internal sealed class LlamaReleases(IEgressClient egress)
{
    /// <summary>The repository.</summary>
    public const string Repository = "ggml-org/llama.cpp";

    /// <summary>The hosts its files come from: GitHub, and GitHub's file servers it redirects to.</summary>
    public static readonly IReadOnlyList<string> Hosts = ["github.com", ".githubusercontent.com"];

    private const string Api = "https://api.github.com";
    private const int MaxListing = 8 * 1024 * 1024;

    private static readonly Lazy<LlamaReleasesFile> Shipped = new(static () =>
    {
        using Stream stream = typeof(LlamaReleases).Assembly.GetManifestResourceStream("Ag1.Host.LocalModels.Sources.LlamaReleases.json")
            ?? throw new InvalidOperationException("The build has no LlamaReleases.json.");
        return JsonSerializer.Deserialize(stream, LocalJsonContext.Default.LlamaReleasesFile) ?? throw new InvalidOperationException("LlamaReleases.json is empty.");
    });

    /// <summary>The tested release this build pins.</summary>
    public static LlamaRelease Tested => Shipped.Value.Tested;

    /// <summary>Where a release's file is fetched from.</summary>
    public static string Url(string tag, string asset) => $"https://github.com/{Repository}/releases/download/{Uri.EscapeDataString(tag)}/{Uri.EscapeDataString(asset)}";

    /// <summary>The newest build GitHub lists: the first release, not a draft, whose tag is a build number and which has Windows files.</summary>
    /// <exception cref="Ag1Exception">GitHub could not be read, or lists no such release.</exception>
    public async Task<LlamaRelease> LatestAsync(CancellationToken cancellationToken)
    {
        var request = new EgressRequest(
            "GET",
            new Uri($"{Api}/repos/{Repository}/releases?per_page=10"),
            [new("Accept", "application/vnd.github+json"), new("X-GitHub-Api-Version", "2022-11-28")],
            [],
            Body: null,
            new EgressScope([Api], Local: false));
        using JsonDocument listing = await ReadAsync(request, cancellationToken).ConfigureAwait(false);
        if (listing.RootElement.ValueKind != JsonValueKind.Array)
        {
            throw Refused("GitHub's list of llama.cpp releases was not a list.");
        }

        foreach (JsonElement release in listing.RootElement.EnumerateArray())
        {
            string? tag = Text(release, "tag_name");
            if (tag is null || !IsBuild(tag) || release.TryGetProperty("draft", out JsonElement draft) && draft.ValueKind == JsonValueKind.True)
            {
                continue;
            }

            LlamaAsset[] assets = release.TryGetProperty("assets", out JsonElement listed) && listed.ValueKind == JsonValueKind.Array
                ? [.. listed.EnumerateArray().Select(Asset).OfType<LlamaAsset>().Where(static asset => asset.Name.Contains("-win-", StringComparison.Ordinal))]
                : [];
            if (assets.Length > 0)
            {
                return new LlamaRelease(tag, Text(release, "published_at"), assets);
            }
        }

        throw Refused("GitHub lists no recent llama.cpp build with files for Windows.");
    }

    private static bool IsBuild(string tag) => tag.Length is > 1 and <= 12 && tag[0] == 'b' && tag[1..].All(char.IsAsciiDigit);

    private static LlamaAsset? Asset(JsonElement asset)
    {
        string? name = Text(asset, "name");
        long size = asset.TryGetProperty("size", out JsonElement bytes) && bytes.TryGetInt64(out long given) ? given : 0;
        string? digest = Text(asset, "digest");
        bool safe = name is not null && name.Length <= 200 && name.All(static character => char.IsAsciiLetterOrDigit(character) || character is '-' or '.' or '_');
        return safe && size > 0
            ? new LlamaAsset(name!, size, digest is not null && digest.StartsWith("sha256:", StringComparison.Ordinal) && digest.Length == 71 ? digest[7..].ToLowerInvariant() : null)
            : null;
    }

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private async Task<JsonDocument> ReadAsync(EgressRequest request, CancellationToken cancellationToken)
    {
        EgressResponse response;
        try
        {
            response = await egress.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (Ag1Exception unreachable) when (!cancellationToken.IsCancellationRequested)
        {
            throw Refused("GitHub could not be reached to find the newest llama.cpp: " + unreachable.Message);
        }

        await using (response.ConfigureAwait(false))
        {
            if (response.Status != 200)
            {
                throw Refused($"GitHub answered {response.Status} when asked for the newest llama.cpp; the tested build can be downloaded instead.");
            }

            using var kept = new MemoryStream();
            byte[] buffer = new byte[64 * 1024];
            int read;
            while ((read = await response.Body.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                if (kept.Length + read > MaxListing)
                {
                    throw Refused("GitHub's list of llama.cpp releases was larger than expected.");
                }

                await kept.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            }

            try
            {
                return JsonDocument.Parse(kept.ToArray(), new JsonDocumentOptions { MaxDepth = 32 });
            }
            catch (JsonException)
            {
                throw Refused("GitHub's list of llama.cpp releases could not be read.");
            }
        }
    }

    private static Ag1Exception Refused(string message) => new(ErrorCodes.LocalDownloadFailed, message);
}
