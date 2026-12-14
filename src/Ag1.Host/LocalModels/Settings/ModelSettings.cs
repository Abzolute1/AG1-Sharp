using System.Globalization;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Host.LocalModels.Fit;
using Ag1.Host.LocalModels.Library;

namespace Ag1.Host.LocalModels.Settings;

/// <summary>
/// Each model's settings, saved by its identity in the library's file (owner's decisions of 2026-12-03): a value the owner chose, or
/// else the suggestion for this model on this PC; with each, what it does in one line. Nothing a backend does touches them. The exact
/// <c>llama-server</c> arguments come from <see cref="LlamaArguments.Build"/>.
/// </summary>
internal sealed class ModelSettings(ModelLibrary library, MachineSource machine, Func<string, bool> backendExists)
{
    /// <summary>The settings of the model <paramref name="id"/>.</summary>
    public LocalSettingsBody Read(string id) => Describe(library.Get(id));

    /// <summary>Changes some settings of a model, or its pinned backend; an empty value goes back to the suggestion.</summary>
    /// <exception cref="Ag1Exception">A value is not one its setting takes, the key is unknown, or the backend does not exist.</exception>
    public LocalSettingsBody Write(LocalSettingsWriteBody change)
    {
        ArgumentNullException.ThrowIfNull(change);
        LibraryModel model = library.Get(change.Id);
        SavedSettings saved = library.SettingsOf(change.Id);
        var values = new Dictionary<string, string>(saved.Values ?? new Dictionary<string, string>(StringComparer.Ordinal), StringComparer.Ordinal);
        foreach ((string key, string raw) in change.Values)
        {
            SettingDefinition definition = Definitions(model).FirstOrDefault(one => string.Equals(one.Key, key, StringComparison.Ordinal))
                ?? throw new Ag1Exception(ErrorCodes.LocalSettingInvalid, $"'{key}' is not a setting of this model. Its settings are: {string.Join(", ", Definitions(model).Select(static one => one.Key))}.");
            if (string.IsNullOrWhiteSpace(raw))
            {
                values.Remove(key);
            }
            else
            {
                values[key] = SettingValues.Normalize(definition, raw);
            }
        }

        string? backend = saved.BackendId;
        if (change.PinBackend)
        {
            backend = change.BackendId is null || backendExists(change.BackendId)
                ? change.BackendId
                : throw new Ag1Exception(ErrorCodes.LocalBackendRefused, $"There is no backend '{change.BackendId}'. 'ag1s local backends' lists them.");
        }

        library.SaveSettings(change.Id, saved with { Values = values, BackendId = backend, Exact = IsExact(model, saved) });
        return Describe(model);
    }

    /// <summary>Forgets the saved values of the model <paramref name="id"/>, keeping its pinned backend.</summary>
    public LocalSettingsBody Reset(string id)
    {
        LibraryModel model = library.Get(id);
        // Back to the suggestions: a command line the owner wrote no longer stands in for them.
        library.SaveSettings(id, library.SettingsOf(id) is { BackendId: { } backend } ? new SavedSettings(BackendId: backend, Exact: false) : new SavedSettings(Exact: false));
        return Describe(model);
    }

    /// <summary>The fit of <paramref name="model"/> with its own settings; null when it has none saved.</summary>
    public FitPlan? OwnFit(LibraryModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return library.SettingsOf(model.Entry.Id).Values is { Count: > 0 } ? Effective(model).Fit : null;
    }

    /// <summary>The arguments that start <paramref name="model"/> with its settings.</summary>
    public IReadOnlyList<string> Arguments(LibraryModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return Build(model, Effective(model).Values);
    }

    /// <summary>
    /// Whether <paramref name="saved"/> is a whole command line the owner wrote: as it says, or, in a library from before it said, a model
    /// the import of <c>local-server.txt</c> added with values.
    /// </summary>
    public static bool IsExact(LibraryModel model, SavedSettings saved)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(saved);
        return saved.Exact ?? (string.Equals(model.Entry.Source, Backends.LocalServerImport.Source, StringComparison.Ordinal) && saved.Values is { Count: > 0 });
    }

    /// <summary>
    /// The settings a model shows: every one, but the experts setting only for a mixture-of-experts model, the word table's only for a
    /// model with one, and the draft head's only for a model with one.
    /// </summary>
    private static IEnumerable<SettingDefinition> Definitions(LibraryModel model) =>
        SettingCatalog.Every.Where(definition => definition.Key switch
        {
            SettingCatalog.CpuMoe => model.Facts?.Experts is not null,
            SettingCatalog.TableOnDisk => model.Facts?.HasTable == true,
            SettingCatalog.DraftHead => model.Facts?.HasDraftHead == true,
            _ => true,
        });

    private static IReadOnlyList<string> Build(LibraryModel model, IReadOnlyDictionary<string, string> effective) =>
        LlamaArguments.Build(model.Entry.Path, model.Projector, Path.GetFileNameWithoutExtension(model.Entry.Path), LlamaArguments.DefaultPort, effective);

    private LocalSettingsBody Describe(LibraryModel model)
    {
        (IReadOnlyDictionary<string, string?> suggested, IReadOnlyDictionary<string, string> chosen, IReadOnlyDictionary<string, string> effective, FitPlan fit) = Effective(model);
        IReadOnlyList<string> arguments = Build(model, effective);
        SettingBody[] settings = [.. Definitions(model).Select(definition => new SettingBody(
            definition.Key,
            definition.Label,
            definition.Explanation,
            definition.Kind,
            chosen.GetValueOrDefault(definition.Key),
            suggested.GetValueOrDefault(definition.Key),
            effective.GetValueOrDefault(definition.Key),
            definition.Choices,
            definition.Advanced))];
        return new LocalSettingsBody(model.Entry.Id, settings, arguments, WindowsCommandLine.Join(arguments), LocalBodies.Fit(fit), library.SettingsOf(model.Entry.Id).BackendId);
    }

    /// <summary>The suggestion, the owner's values, what is used, and the fit of what is used.</summary>
    private (IReadOnlyDictionary<string, string?> Suggested, IReadOnlyDictionary<string, string> Chosen, IReadOnlyDictionary<string, string> Values, FitPlan Fit) Effective(LibraryModel model)
    {
        FitBudget budget = machine.Budget;
        FitPlan plan = LocalLibraryMethods.Suggest(model, budget);
        IReadOnlyDictionary<string, string?> suggested = Suggest(model, plan, budget);
        SavedSettings saved = library.SettingsOf(model.Entry.Id);
        IReadOnlyDictionary<string, string> chosen = saved.Values ?? new Dictionary<string, string>(StringComparer.Ordinal);
        bool exact = IsExact(model, saved);
        var effective = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (SettingDefinition definition in Definitions(model))
        {
            // The owner's own command line, adopted: what it does not name is llama.cpp's own default, never a suggestion.
            if ((chosen.GetValueOrDefault(definition.Key) ?? (exact ? null : suggested.GetValueOrDefault(definition.Key))) is { } value)
            {
                effective[definition.Key] = value;
            }
        }

        return (suggested, chosen, effective, chosen.Count == 0 || model.Facts?.Shape is not { } shape ? plan : FitEstimator.Evaluate(shape, budget, Choice(shape, budget, effective, plan.Choice)));
    }

    /// <summary>The suggested value of each setting: the estimate's, the publisher's sampling, and the plain defaults.</summary>
    private static Dictionary<string, string?> Suggest(LibraryModel model, FitPlan plan, FitBudget budget)
    {
        FitChoice? choice = plan.Choice;
        var sampling = PublisherSampling.Of(model.Facts);
        return new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            [SettingCatalog.Context] = Text(choice?.Context),
            [SettingCatalog.GpuLayers] = choice is null ? null : choice.GpuLayers >= (model.Facts?.Shape?.Layers ?? int.MaxValue) ? SettingCatalog.All : Text(choice.GpuLayers),
            [SettingCatalog.CpuMoe] = Text(choice?.CpuMoeLayers),
            [SettingCatalog.Threads] = Text(budget.PhysicalCores),
            [SettingCatalog.Batch] = Text(choice?.Batch),
            [SettingCatalog.UBatch] = Text(choice?.UBatch),
            [SettingCatalog.Flash] = choice is null ? null : budget.HasGpu ? "on" : "auto",
            [SettingCatalog.KvCache] = choice?.KvCache,
            [SettingCatalog.Mmap] = "on",
            [SettingCatalog.Mlock] = "off",
            [SettingCatalog.TableOnDisk] = "on",
            [SettingCatalog.DraftHead] = "off",
            [SettingCatalog.Temperature] = Text(sampling.Temperature),
            [SettingCatalog.TopP] = Text(sampling.TopP),
            [SettingCatalog.TopK] = Text(sampling.TopK),
            [SettingCatalog.MinP] = Text(sampling.MinP),
        };
    }

    /// <summary>The memory side of the settings used, for the fit of the owner's own choice.</summary>
    private static FitChoice Choice(ModelShape shape, FitBudget budget, Dictionary<string, string> effective, FitChoice? suggested)
    {
        int Number(string key, int fallback) => effective.TryGetValue(key, out string? value) && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : fallback;
        string layers = effective.GetValueOrDefault(SettingCatalog.GpuLayers) ?? SettingCatalog.All;
        string flash = effective.GetValueOrDefault(SettingCatalog.Flash) ?? "auto";
        return new FitChoice(
            Number(SettingCatalog.Context, suggested?.Context ?? (int)Math.Min(shape.TrainedContext, 4_096)),
            string.Equals(layers, SettingCatalog.All, StringComparison.Ordinal) ? shape.Layers : Number(SettingCatalog.GpuLayers, shape.Layers),
            Number(SettingCatalog.CpuMoe, 0),
            Number(SettingCatalog.Batch, 2_048),
            Number(SettingCatalog.UBatch, 512),
            Number(SettingCatalog.Threads, budget.PhysicalCores),
            effective.GetValueOrDefault(SettingCatalog.KvCache) ?? "f16",
            !string.Equals(flash, "off", StringComparison.Ordinal));
    }

    private static string? Text(long? number) => number?.ToString(CultureInfo.InvariantCulture);

    private static string? Text(double? number) => number?.ToString("0.###", CultureInfo.InvariantCulture);
}
