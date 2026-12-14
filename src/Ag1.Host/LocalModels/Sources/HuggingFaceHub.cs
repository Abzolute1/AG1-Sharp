using System.Text.Json;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;
using Ag1.Host.LocalModels.Library;

namespace Ag1.Host.LocalModels.Sources;

/// <summary>
/// Hugging Face, read without an account or a token: a repository's licence and whether it is open (a gated or private one is refused),
/// and its GGUF files with the size and SHA-256 Hugging Face lists for each. Files are fetched from <c>huggingface.co</c>, which sends
/// them on to its file servers under <c>.huggingface.co</c> and <c>.hf.co</c>; no other host is followed.
/// </summary>
internal sealed class HuggingFaceHub(IEgressClient egress)
{
    /// <summary>The site.</summary>
    public const string Origin = "https://huggingface.co";

    /// <summary>The hosts its files come from.</summary>
    public static readonly IReadOnlyList<string> Hosts = ["huggingface.co", ".huggingface.co", ".hf.co"];

    private const int MaxAnswer = 8 * 1024 * 1024;

    /// <summary>Where a file of a repository is fetched from.</summary>
    public static string Url(string repository, string path) =>
        $"{Origin}/{repository}/resolve/main/{string.Join('/', path.Split('/').Select(Uri.EscapeDataString))}";

    /// <summary>The repository's licence and its GGUF model files (a split model once, by its first part, with every part).</summary>
    /// <exception cref="Ag1Exception">It is not there, not open to everyone, or could not be read.</exception>
    public async Task<(string? Licence, IReadOnlyList<HfFile> Files)> ReadAsync(string repository, CancellationToken cancellationToken)
    {
        string? licence;
        using (JsonDocument model = await GetAsync($"/api/models/{repository}", repository, cancellationToken).ConfigureAwait(false))
        {
            JsonElement root = model.RootElement;
            bool open = root.TryGetProperty("gated", out JsonElement gated) && gated.ValueKind == JsonValueKind.False
                && !(root.TryGetProperty("private", out JsonElement hidden) && hidden.ValueKind == JsonValueKind.True);
            if (!open)
            {
                throw Refused($"{repository} is gated: its publisher asks people to sign in and accept terms first. Only models anyone may download are offered.");
            }

            licence = Licence(root);
        }

        using JsonDocument tree = await GetAsync($"/api/models/{repository}/tree/main?recursive=true", repository, cancellationToken).ConfigureAwait(false);
        if (tree.RootElement.ValueKind != JsonValueKind.Array)
        {
            throw Refused($"Hugging Face's list of the files of {repository} could not be read.");
        }

        var listed = new List<(string Path, long Bytes, string? Sha256)>();
        foreach (JsonElement entry in tree.RootElement.EnumerateArray())
        {
            if (Text(entry, "type") is "file" && Text(entry, "path") is { } path && path.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase)
                && !path.Contains("mmproj", StringComparison.OrdinalIgnoreCase) && entry.TryGetProperty("size", out JsonElement size) && size.TryGetInt64(out long bytes))
            {
                string? oid = entry.TryGetProperty("lfs", out JsonElement lfs) && lfs.ValueKind == JsonValueKind.Object ? Text(lfs, "oid") : null;
                listed.Add((path, bytes, oid is { Length: 64 } && oid.All(char.IsAsciiHexDigit) ? oid.ToLowerInvariant() : null));
            }
        }

        return (licence, Group(listed));
    }

    /// <summary>The files as models: a split model's parts under its first part, in order; a later part alone is not a model.</summary>
    private static List<HfFile> Group(List<(string Path, long Bytes, string? Sha256)> listed)
    {
        var files = new List<HfFile>();
        foreach ((string path, long bytes, string? sha256) in listed.OrderBy(static file => file.Path, StringComparer.Ordinal))
        {
            if (ModelFiles.Split(path) is not { } split)
            {
                files.Add(new HfFile(path, [new HfPart(path, bytes, sha256)]));
                continue;
            }

            if (split.Index != 1)
            {
                continue;
            }

            string folder = path.Contains('/', StringComparison.Ordinal) ? path[..(path.LastIndexOf('/') + 1)] : string.Empty;
            List<HfPart> parts = [];
            for (int index = 1; index <= split.Count; index++)
            {
                string part = $"{folder}{Path.GetFileName(split.Stem)}-{index:D5}-of-{split.Count:D5}.gguf";
                if (listed.FirstOrDefault(one => string.Equals(one.Path, part, StringComparison.Ordinal)) is { Path: not null } found)
                {
                    parts.Add(new HfPart(found.Path, found.Bytes, found.Sha256));
                }
            }

            if (parts.Count == split.Count)
            {
                files.Add(new HfFile(path, parts));
            }
        }

        return files;
    }

    private static string? Licence(JsonElement root)
    {
        if (root.TryGetProperty("cardData", out JsonElement card) && card.ValueKind == JsonValueKind.Object && Text(card, "license") is { Length: > 0 and <= 64 } stated)
        {
            return stated;
        }

        return root.TryGetProperty("tags", out JsonElement tags) && tags.ValueKind == JsonValueKind.Array
            ? tags.EnumerateArray().Where(static tag => tag.ValueKind == JsonValueKind.String).Select(static tag => tag.GetString()!).FirstOrDefault(static tag => tag.StartsWith("license:", StringComparison.Ordinal) && tag.Length <= 72)?[8..]
            : null;
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private async Task<JsonDocument> GetAsync(string path, string repository, CancellationToken cancellationToken)
    {
        var request = new EgressRequest("GET", new Uri(Origin + path), [new("Accept", "application/json")], [], Body: null, new EgressScope([Origin], Local: false));
        EgressResponse response;
        try
        {
            response = await egress.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (Ag1Exception unreachable) when (!cancellationToken.IsCancellationRequested)
        {
            throw Refused("Hugging Face could not be reached: " + unreachable.Message);
        }

        await using (response.ConfigureAwait(false))
        {
            if (response.Status is 401 or 403 or 404)
            {
                throw Refused($"Hugging Face has no public repository {repository}. Check the name; gated and private ones are not offered.");
            }

            if (response.Status != 200)
            {
                throw Refused($"Hugging Face answered {response.Status} when asked about {repository}. Try again later.");
            }

            using var kept = new MemoryStream();
            byte[] buffer = new byte[64 * 1024];
            int read;
            while ((read = await response.Body.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                if (kept.Length + read > MaxAnswer)
                {
                    throw Refused($"Hugging Face's answer about {repository} was larger than expected.");
                }

                await kept.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            }

            try
            {
                return JsonDocument.Parse(kept.ToArray(), new JsonDocumentOptions { MaxDepth = 32 });
            }
            catch (JsonException)
            {
                throw Refused($"Hugging Face's answer about {repository} could not be read.");
            }
        }
    }

    private static Ag1Exception Refused(string message) => new(ErrorCodes.LocalDownloadRefused, message);
}
