using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Host.LocalModels.Downloads;
using Ag1.Host.LocalModels.Fit;
using Ag1.Host.LocalModels.Library;

namespace Ag1.Host.LocalModels.Sources;

/// <summary>
/// <c>huggingface.catalog</c>, <c>.resolve</c> and <c>.download</c> (owner's decisions of 2026-12-03, "add both"): a short list of
/// recommended models whose size, licence and fit on this PC are known before any download ("too large for this PC" is said before, not
/// after), and a model named by a pasted link or <c>owner/name</c>. No account, no token, no gated model. A model goes into the models
/// folder, is verified against the SHA-256 Hugging Face lists, and joins the library.
/// </summary>
internal sealed class HuggingFaceMethods(HuggingFaceHub hub, ModelLibrary library, MachineSource machine, DownloadEngine engine)
{
    private static readonly Lazy<HfCatalogFile> Shipped = new(static () =>
    {
        using Stream stream = typeof(HuggingFaceMethods).Assembly.GetManifestResourceStream("Ag1.Host.LocalModels.Sources.HuggingFaceModels.json")
            ?? throw new InvalidOperationException("The build has no HuggingFaceModels.json.");
        return JsonSerializer.Deserialize(stream, LocalJsonContext.Default.HfCatalogFile) ?? throw new InvalidOperationException("HuggingFaceModels.json is empty.");
    });

    /// <summary>The recommended models this build ships.</summary>
    public static IReadOnlyList<HfCatalogEntry> Recommended => Shipped.Value.Models;

    /// <summary>The recommended models, each with its fit on this PC.</summary>
    public HuggingFaceCatalogBody Catalog()
    {
        FitBudget budget = machine.Budget;
        string folder = library.DownloadFolder;
        return new HuggingFaceCatalogBody([.. Recommended.Select(entry => Body(entry, budget, folder))], folder);
    }

    /// <summary>The GGUF files of the repository a pasted reference names, each with its fit.</summary>
    public async Task<HuggingFaceResolvedBody> ResolveAsync(string reference, CancellationToken cancellationToken)
    {
        HfReference named = HfReference.Parse(reference);
        (string? licence, IReadOnlyList<HfFile> files) = await hub.ReadAsync(named.Repository, cancellationToken).ConfigureAwait(false);
        FitBudget budget = machine.Budget;
        string folder = library.DownloadFolder;
        return new HuggingFaceResolvedBody(named.Repository, [.. Matching(named, files).Select(file => Body(named.Repository, file, licence, budget, folder))], licence);
    }

    /// <summary>Starts the download of a recommended model, or of the one file a pasted reference names.</summary>
    public async Task<DownloadBody> DownloadAsync(HuggingFaceDownloadBody request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        string folder = request.Folder is null ? library.DownloadFolder
            : Path.IsPathFullyQualified(request.Folder) ? request.Folder : throw Refused($"A folder is named by its full path, starting with its drive; '{request.Folder}' is not one.");
        if (request.CatalogId is { } id)
        {
            HfCatalogEntry entry = Recommended.FirstOrDefault(one => string.Equals(one.Id, id, StringComparison.Ordinal))
                ?? throw Refused($"'{id}' is not one of the recommended models. 'ag1s local download models' lists them.");
            return Start(entry.Repository, entry.Title, [new HfPart(entry.File, entry.Bytes, entry.Sha256)], folder);
        }

        HfReference named = HfReference.Parse(request.Reference ?? throw Refused("Name a recommended model, or paste a link to a model on Hugging Face."));
        (_, IReadOnlyList<HfFile> files) = await hub.ReadAsync(named.Repository, cancellationToken).ConfigureAwait(false);
        HfFile[] matching = [.. Matching(named, files)];
        return matching.Length switch
        {
            1 => Start(named.Repository, Path.GetFileNameWithoutExtension(matching[0].Path), matching[0].Parts, folder),
            0 => throw Refused($"{named.Repository} has no GGUF file{(named.File ?? named.Quantisation) switch { null => string.Empty, var asked => " matching " + asked }}."),
            _ => throw Refused($"{named.Repository} has several models: {string.Join(", ", matching.Take(8).Select(static file => file.Path))}. Name one, such as {named.Repository}/{matching[0].Path}."),
        };
    }

    /// <summary>The files a reference names: the one file, those of the quantisation asked for, or all.</summary>
    private static IEnumerable<HfFile> Matching(HfReference named, IReadOnlyList<HfFile> files) =>
        named.File is { } file ? files.Where(one => string.Equals(one.Path, file, StringComparison.Ordinal) || one.Parts.Any(part => string.Equals(part.Path, file, StringComparison.Ordinal)))
        : named.Quantisation is { } quantisation ? files.Where(one => string.Equals(Gguf.QuantNames.Of(Path.GetFileName(one.Path), null), quantisation.ToUpperInvariant(), StringComparison.Ordinal))
        : files;

    private DownloadBody Start(string repository, string title, IReadOnlyList<HfPart> parts, string folder)
    {
        string first = Path.Combine(folder, Path.GetFileName(parts[0].Path));
        if (File.Exists(first))
        {
            library.Add(first, "downloaded");
            throw Refused($"{Path.GetFileName(first)} is already in {folder}; it is in the library now, with nothing downloaded.");
        }

        DownloadFile[] files = [.. parts.Select(part => new DownloadFile(HuggingFaceHub.Url(repository, part.Path), Path.GetFileName(part.Path), Path.Combine(folder, Path.GetFileName(part.Path)), part.Bytes, part.Sha256))];
        return engine.Start(new DownloadRecord(
            string.Empty,
            ModelFinisher.Kind,
            title,
            first,
            DownloadStages.Resolving,
            files,
            HuggingFaceHub.Hosts,
            0,
            new Dictionary<string, string>(StringComparer.Ordinal) { ["repository"] = repository },
            default));
    }

    private static HuggingFaceModelBody Body(HfCatalogEntry entry, FitBudget budget, string folder) => new(
        entry.Id,
        entry.Title,
        entry.Repository,
        entry.File,
        entry.Bytes,
        entry.Publisher,
        LocalBodies.Fit(FitEstimator.Suggest(entry.Shape.ToShape(entry.Bytes, entry.Quantisation), null, budget)),
        entry.Quantisation,
        entry.Licence,
        entry.Summary,
        File.Exists(Path.Combine(folder, entry.File)));

    private static HuggingFaceModelBody Body(string repository, HfFile file, string? licence, FitBudget budget, string folder)
    {
        HfCatalogEntry? known = Recommended.FirstOrDefault(entry => string.Equals(entry.Repository, repository, StringComparison.OrdinalIgnoreCase) && string.Equals(entry.File, file.Path, StringComparison.Ordinal));
        FitPlan fit = known is null ? FitEstimator.BySize(file.Bytes, budget) : FitEstimator.Suggest(known.Shape.ToShape(file.Bytes, known.Quantisation), null, budget);
        string name = Path.GetFileName(file.Path);
        return new HuggingFaceModelBody(
            repository + "/" + file.Path,
            known?.Title ?? Path.GetFileNameWithoutExtension(name),
            repository,
            file.Path,
            file.Bytes,
            repository.Split('/')[0],
            LocalBodies.Fit(fit),
            Gguf.QuantNames.Of(name, null),
            licence,
            known?.Summary,
            File.Exists(Path.Combine(folder, name)));
    }

    private static Ag1Exception Refused(string message) => new(ErrorCodes.LocalDownloadRefused, message);
}
