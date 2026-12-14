namespace Ag1.Host.LocalModels.Backends;

/// <summary>
/// One backend: a llama.cpp folder holding <c>llama-server.exe</c>, or a program the owner named that starts a server by its own
/// command (Strata's launcher, say), with the name and description the owner gave it.
/// </summary>
/// <param name="Id">Its id: short, made once, never reused.</param>
/// <param name="Name">Its name.</param>
/// <param name="Description">Its description; null for none.</param>
/// <param name="Folder">Its folder; for one with its own command, the folder of its program.</param>
/// <param name="Owned">Whether the product downloaded it into its own folder; false for one used by reference.</param>
/// <param name="Version">Its llama.cpp build, such as <c>b12606</c>; null when unknown.</param>
/// <param name="Flavour">What it runs on, such as <c>CUDA 12</c>; null when unknown.</param>
/// <param name="AddedUtc">When it was added.</param>
/// <param name="Program">For one started by its own command, the program's full path; null for a llama.cpp folder.</param>
/// <param name="Arguments">For one started by its own command, its arguments exactly as the owner gave them; null for none.</param>
internal sealed record BackendEntry(string Id, string Name, string? Description, string Folder, bool Owned, string? Version, string? Flavour, DateTimeOffset AddedUtc, string? Program = null, string? Arguments = null)
{
    /// <summary>Whether it is started by its own command rather than as <c>llama-server.exe</c> with the Host's arguments.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasCommand => Program is not null;

    /// <summary>The program it starts: its own, or its folder's <c>llama-server.exe</c>.</summary>
    public string ServerPath() => Program ?? Path.Combine(Folder, BackendFolders.ServerName);
}
