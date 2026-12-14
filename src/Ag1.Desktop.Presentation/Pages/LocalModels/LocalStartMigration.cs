using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Design;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// The desktop's older choice of local models for the model menu (<see cref="DisplayPreferences.LocalMenu"/>, kept as
/// <c>localmodels.menu</c>) handed to the Host, once (D-P8-97, 2026-12-04). That choice was a set, and the server started the first model
/// of the library it held, so with two models chosen the older one always won; the Host now keeps one model to start with. An owner
/// with that preference and no choice in the Host gets the first model, in the library's order, the preference holds; an empty
/// preference hands over nothing. Either way the preference is then cleared, so it is never written again, and a Host that already
/// holds a choice keeps it. A Host from before keeps no choice: the preference stays for it.
/// </summary>
public static class LocalStartMigration
{
    /// <summary>
    /// Hands <paramref name="preferences"/>' older choice to the Host of <paramref name="calls"/> when <paramref name="library"/> (its
    /// <c>localmodel.list</c>) says it keeps one; the library as it stands after.
    /// </summary>
    public static async Task<LocalModelListBody> RunAsync(ISettingsCalls calls, DisplayPreferences preferences, LocalModelListBody library, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(calls);
        ArgumentNullException.ThrowIfNull(preferences);
        ArgumentNullException.ThrowIfNull(library);
        if (library.Start is not { } start || preferences.LocalMenu is not { } menu || !calls.IsOwner)
        {
            return library;
        }

        if (start.ChosenId is null && library.Models.FirstOrDefault(model => menu.Contains(model.Id, StringComparer.Ordinal)) is { } first)
        {
            library = await calls.CallAsync<LocalStartSetBody, LocalModelListBody>(LocalMethods.StartSet, new LocalStartSetBody(first.Id), cancellationToken).ConfigureAwait(false);
        }

        preferences.LocalMenu = null;
        return library;
    }
}
