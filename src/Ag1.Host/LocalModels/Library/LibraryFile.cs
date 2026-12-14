namespace Ag1.Host.LocalModels.Library;

/// <summary>
/// The form of <c>local\models.json</c>: the models the owner added, the folders watched, and every model's saved settings, by its
/// identity. Settings outlive the entry: a model removed and added again, or found again after a move, has them back, and nothing a
/// backend does touches them.
/// </summary>
/// <param name="Version">The format's version: 1.</param>
/// <param name="Models">The models of the library.</param>
/// <param name="Folders">The folders watched for models.</param>
/// <param name="Settings">Each model's saved settings, by identity.</param>
/// <param name="Forgotten">The identities the owner removed, which a folder scan does not add again; adding the file by hand does.</param>
/// <param name="ImportedLocalServer">Whether the desktop's <c>local-server.txt</c> was read once into the library, the settings and the backends.</param>
/// <param name="DownloadFolder">Where a downloaded model goes; null for the first watched folder, else the default.</param>
/// <param name="StartModel">The identity of the model the owner chose to start the local server with (D-P8-97); null when none is chosen.</param>
internal sealed record LibraryFile(
    int Version,
    IReadOnlyList<LibraryEntry>? Models = null,
    IReadOnlyList<string>? Folders = null,
    IReadOnlyDictionary<string, SavedSettings>? Settings = null,
    IReadOnlyList<string>? Forgotten = null,
    bool ImportedLocalServer = false,
    string? DownloadFolder = null,
    string? StartModel = null);
