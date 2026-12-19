using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.Presentation.Shell;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// The plan to start the local model server from the settings of Models → Local models, instead of the older
/// <c>local-server.txt</c>: the model the Host says the server starts with (D-P8-97, 2026-12-04: the one the owner chose when it can run
/// here, else the library's first that can), its saved settings as the Host turns them into <c>llama-server</c> arguments
/// (<c>localmodel.settings.read</c>), and the server program of the backend pinned to it, else the default backend (<c>backend.list</c>);
/// a backend started by its own command is that program with exactly its own arguments, and the Host's are not passed.
/// An older Host that keeps no such choice is planned as before: the library's first model the desktop's own model-menu choice holds
/// that can run here (no problem with its file, not too large for this PC), or, before any choice, the first that can run. A Host
/// without a library, or a library with nothing that can run, gives no plan, and the older file is used; an older Host's choice of no
/// model at all gives a plan that says so and starts nothing.
/// </summary>
public static class LocalLaunchPlans
{
    /// <summary>The server program's name in a backend's folder.</summary>
    public const string ServerProgram = "llama-server.exe";

    /// <summary>What the plan says when the user chose no model for the model menu, with a Host from before 2026-12-04.</summary>
    public const string NoneChosen = "No local model is chosen for the model menu. Choose one in Settings, Models, Local models.";

    /// <summary>Whether <paramref name="model"/> can run on this PC: its file is usable and it is not too large.</summary>
    public static bool CanRun(LocalModelBody model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return model.Problem is null && !string.Equals(model.Fit?.Verdict, FitVerdicts.TooLarge, StringComparison.Ordinal);
    }

    /// <summary>
    /// The model an older Host's server runs: the first of <paramref name="models"/>, in the library's order, that can run and that
    /// <paramref name="menu"/> holds; the first that can run when <paramref name="menu"/> is null (the user never chose); null when none.
    /// </summary>
    public static LocalModelBody? Pick(IEnumerable<LocalModelBody> models, IReadOnlyCollection<string>? menu)
    {
        ArgumentNullException.ThrowIfNull(models);
        return models.FirstOrDefault(model => CanRun(model) && (menu is null || menu.Contains(model.Id, StringComparer.Ordinal)));
    }

    /// <summary>
    /// The model the server starts with in <paramref name="library"/>: the Host's when it says one; when it says none can start (no
    /// backend yet, say), the first that can run here, so the plan can say what is missing; for an older Host, <see cref="Pick"/> on
    /// <paramref name="menu"/>.
    /// </summary>
    public static LocalModelBody? Starting(LocalModelListBody library, IReadOnlyCollection<string>? menu)
    {
        ArgumentNullException.ThrowIfNull(library);
        return library.Start switch
        {
            { Id: { } id } => library.Models.FirstOrDefault(model => string.Equals(model.Id, id, StringComparison.Ordinal)),
            { } => Pick(library.Models, null),
            null => Pick(library.Models, menu),
        };
    }

    /// <summary>
    /// The plan from <paramref name="calls"/>; null only when the Host has no library. The
    /// desktop's older model-menu choice in <paramref name="preferences"/> is handed to a Host that keeps the start model, once
    /// (<see cref="LocalStartMigration"/>), and read only for an older Host.
    /// </summary>
    public static async Task<LocalLaunchPlan?> FromHostAsync(ISettingsCalls calls, DisplayPreferences? preferences, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(calls);
        bool hasLibrary = false;
        try
        {
            LocalModelListBody library = await calls.CallAsync<EmptyBody, LocalModelListBody>(LocalMethods.ModelList, new EmptyBody(), cancellationToken).ConfigureAwait(false);
            hasLibrary = true;
            if (preferences is not null)
            {
                library = await LocalStartMigration.RunAsync(calls, preferences, library, cancellationToken).ConfigureAwait(false);
            }

            IReadOnlyCollection<string>? menu = library.Start is null ? preferences?.LocalMenu : null;
            LocalModelBody? model = Starting(library, menu);
            if (model is null)
            {
                return new LocalLaunchPlan(null, string.Empty, string.Empty, NoneChosen);
            }

            LocalSettingsBody settings = await calls.CallAsync<LocalModelRefBody, LocalSettingsBody>(LocalMethods.SettingsRead, new LocalModelRefBody(model.Id), cancellationToken).ConfigureAwait(false);
            BackendListBody backends = await calls.CallAsync<EmptyBody, BackendListBody>(LocalMethods.BackendList, new EmptyBody(), cancellationToken).ConfigureAwait(false);
            string? backendId = settings.BackendId ?? backends.DefaultId;
            BackendBody? backend = backends.Backends.FirstOrDefault(found => string.Equals(found.Id, backendId, StringComparison.Ordinal));
            return backend switch
            {
                null => new LocalLaunchPlan(null, settings.CommandLine, model.Name, "No llama.cpp backend is set up yet. Add one, or download one, in Settings, Models, Backends.", model.Id),
                { HasCommand: true, Present: false } => new LocalLaunchPlan(null, backend.Arguments ?? string.Empty, model.Name, "The backend " + backend.Name + " starts with its own command, and its program " + backend.Program + " is not there any more.", model.Id, OwnCommand: true),
                { HasCommand: true } => new LocalLaunchPlan(backend.Program, backend.Arguments ?? string.Empty, model.Name, ModelId: model.Id, OwnCommand: true),
                { Present: false } => new LocalLaunchPlan(null, settings.CommandLine, model.Name, "The backend " + backend.Name + " has no " + ServerProgram + " in " + backend.Folder + " any more.", model.Id),
                _ => new LocalLaunchPlan(Path.Combine(backend.Folder, ServerProgram), settings.CommandLine, model.Name, ModelId: model.Id),
            };
        }
        catch (HostCallException older) when (!hasLibrary && string.Equals(older.Code, Domain.Errors.ErrorCodes.UnknownKindOrMethod.Value, StringComparison.Ordinal))
        {
            return null;
        }
        catch (Exception failed) when (failed is HostCallException or IOException or ObjectDisposedException)
        {
            return new LocalLaunchPlan(null, string.Empty, string.Empty, "Could not confirm the local model settings. Reconnect and try again. " + failed.Message);
        }
    }
}
