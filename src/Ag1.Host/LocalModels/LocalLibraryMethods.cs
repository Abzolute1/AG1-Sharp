using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Host.LocalModels.Fit;
using Ag1.Host.LocalModels.Library;

namespace Ag1.Host.LocalModels;

/// <summary>
/// <c>localmodel.list</c>, <c>.add</c>, <c>.remove</c>, <c>.scan</c>, <c>.folder.remove</c>, <c>.start.set</c>, <c>.show</c> and
/// <c>.machine</c>: the library with each model's fit on this PC and the model the local server starts with (<paramref name="start"/>,
/// D-P8-97). Files are read on a worker thread, never on the pipe's.
/// </summary>
internal sealed class LocalLibraryMethods(ModelLibrary library, MachineSource machine, Func<string, string?> pinnedBackend, Func<LibraryModel, FitPlan?> ownFit, Func<IReadOnlyList<LocalModelBody>, LocalStartBody> start)
{
    /// <summary>The library.</summary>
    public ModelLibrary Library => library;

    /// <summary>Every model with its fit, the folders, this PC, and the model the local server starts with.</summary>
    public LocalModelListBody List()
    {
        FitBudget budget = machine.Budget;
        LocalModelBody[] models = [.. library.List().Select(model => LocalBodies.Model(model, Suggest(model, budget), pinnedBackend(model.Entry.Id)))];
        return new LocalModelListBody(models, library.Folders, library.DownloadFolder, LocalBodies.Machine(machine.Facts, budget), start(models));
    }

    /// <summary>Chooses the model <paramref name="id"/> to start the local server with; null clears the choice.</summary>
    public LocalModelListBody ChooseStart(string? id)
    {
        library.ChooseStart(id is { Length: > 0 } ? id : null);
        return List();
    }

    /// <summary>Adds the file at <paramref name="path"/>.</summary>
    public LocalModelBody Add(string? path)
    {
        LibraryModel model = library.Add(FullPath(path, "model file"));
        return LocalBodies.Model(model, Suggest(model, machine.Budget), pinnedBackend(model.Entry.Id));
    }

    /// <summary>Forgets the model <paramref name="id"/>.</summary>
    public LocalModelListBody Remove(string id)
    {
        if (!library.Remove(id))
        {
            throw new Ag1Exception(ErrorCodes.LocalModelUnknown, $"No model in the library has the id '{id}'.");
        }

        return List();
    }

    /// <summary>Watches <paramref name="folder"/> when given, and looks through every watched folder.</summary>
    public LocalModelListBody Scan(string? folder)
    {
        library.Scan(folder is null ? null : FullPath(folder, "folder"));
        return List();
    }

    /// <summary>Stops watching <paramref name="folder"/>.</summary>
    public LocalModelListBody ForgetFolder(string? folder)
    {
        library.ForgetFolder(FullPath(folder, "folder"));
        return List();
    }

    /// <summary>The model <paramref name="id"/> with its fit, suggested and with its own settings.</summary>
    public LocalModelDetailBody Show(string id)
    {
        LibraryModel model = library.Get(id);
        FitPlan? own = ownFit(model);
        return new LocalModelDetailBody(LocalBodies.Model(model, Suggest(model, machine.Budget), pinnedBackend(id)), own is null ? null : LocalBodies.Fit(own));
    }

    /// <summary>This PC.</summary>
    public MachineBody Machine() => LocalBodies.Machine(machine.Facts, machine.Budget);

    /// <summary>
    /// The estimate for <paramref name="model"/> with the suggested settings; for Qwen 4, with the micro-batch as large as the batch
    /// when that fits (<see cref="FitEstimator.WholeBatch"/>, D-P8-97: measured on Qwen 4 only, so suggested for it only).
    /// </summary>
    public static FitPlan Suggest(LibraryModel model, FitBudget budget)
    {
        ArgumentNullException.ThrowIfNull(model);
        FitPlan plan = FitEstimator.Suggest(model.Facts?.Shape, model.Facts?.ShapeReason ?? model.Problem, budget);
        return model.Facts is { Shape: { } shape } facts && Settings.PublisherSampling.IsQwen4(facts) ? FitEstimator.WholeBatch(shape, plan, budget) : plan;
    }

    private static string FullPath(string? path, string what) => path is { Length: > 0 } && Path.IsPathFullyQualified(path)
        ? path
        : throw new Ag1Exception(ErrorCodes.LocalModelUnreadable, $"A {what} is named by its full path, starting with its drive, such as C:\\; '{path}' is not one.");
}
