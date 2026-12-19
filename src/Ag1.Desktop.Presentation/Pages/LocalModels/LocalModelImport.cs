using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>Registers selected GGUF files one at a time and refreshes the library once after the batch.</summary>
internal sealed class LocalModelImport(ISettingsCalls calls, IUiDispatcher ui, Action<LocalModelListBody> show, Action<string> note)
{
    /// <summary>
    /// Adds the model files of <paramref name="paths"/>, used where they lie: a picked file or files dropped on the page. Anything not a
    /// <c>.gguf</c> is said plainly and left alone.
    /// </summary>
    internal async Task AddAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(paths);
        string[] models = [.. paths.Where(static path => string.Equals(Path.GetExtension(path), ".gguf", StringComparison.OrdinalIgnoreCase))];
        if (models.Length == 0)
        {
            note(paths.Count == 0 ? string.Empty : "Only .gguf model files can be added. " + Path.GetFileName(paths[0]) + " is not one.");
            return;
        }

        if (!calls.IsOwner)
        {
            return;
        }

        List<string> results = [];
        bool changed = false;
        foreach (string path in models.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                _ = await calls.CallAsync<LocalPathBody, LocalModelBody>(LocalMethods.ModelAdd, new LocalPathBody(path), cancellationToken).ConfigureAwait(false);
                changed = true;
                results.Add(Path.GetFileName(path) + " was added.");
            }
            catch (HostCallException refused)
            {
                results.Add(Path.GetFileName(path) + " — " + SettingsPageModel.Plain(refused));
                if (refused.Code.Length == 0)
                {
                    results.Add("The connection ended. Check the library before retrying any remaining files.");
                    break;
                }
            }
        }

        if (changed)
        {
            results.Add(models.Length == 1 ? "It is used where it lies; nothing was copied." : "Added models stay in their original folders.");
            try
            {
                LocalModelListBody library = await calls.CallAsync<EmptyBody, LocalModelListBody>(LocalMethods.ModelList, new EmptyBody(), cancellationToken).ConfigureAwait(false);
                ui.Post(() => show(library));
            }
            catch (HostCallException refused)
            {
                results.Add("The library could not refresh. " + SettingsPageModel.Plain(refused));
            }
        }

        if (models.Length < paths.Count)
        {
            results.Add("Files that are not .gguf were left out.");
        }

        ui.Post(() => note(string.Join(' ', results)));
    }
}
